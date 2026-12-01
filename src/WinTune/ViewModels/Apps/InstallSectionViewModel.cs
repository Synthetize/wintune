using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using WinTune.Core;
using WinTune.Views;
using Wpf.Ui.Controls;

namespace WinTune.ViewModels.Apps;

/// <summary>
/// Install tab: the user's list of apps grouped in categories, the winget search and detection,
/// and the installation of the selected apps.
/// </summary>
public sealed partial class InstallSectionViewModel : ObservableObject
{
    private readonly AppsPageViewModel _page;

    // While the list is being filled, row changes must not save the profile at every step.
    private bool _loadingApps;

    // Search as you type: starts shortly after the last key pressed.
    private readonly DispatcherTimer _searchTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private int _searchVersion;
    private int _searchesRunning;
    private bool _detecting;
    private bool _resultsFromSearch;

    private string _searchText = "";
    private string _resultsTitle = "";
    private bool _resultsOpen;
    private List<string> _categoryNames = new();
    private string _targetCategory = "";
    private string _newCategoryName = "";
    private string _status = "";
    private bool _busy;

    public InstallSectionViewModel(AppsPageViewModel page)
    {
        _page = page;

        _searchTimer.Tick += async (_, _) =>
        {
            _searchTimer.Stop();
            await SearchAsync(fromTyping: true);
        };

        // While another winget operation runs (update, uninstall) the install buttons wait;
        // apps uninstalled elsewhere lose their "Installed" mark.
        _page.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppsPageViewModel.Working))
            {
                Raise(nameof(IsIdle));
            }
        };
        _page.InstalledChanged += () =>
        {
            ApplyInstalledState();
            UpdateSelectionSummary();
        };
    }

    public ObservableCollection<AppCategoryViewModel> Categories { get; } = new();

    public ObservableCollection<ResultRowViewModel> Results { get; } = new();

    private IEnumerable<AppRowViewModel> AllApps => Categories.SelectMany(c => c.Apps);

    // ---------- State shown on the page ----------

    /// <summary>Text next to the action buttons: progress, or how many apps are selected.</summary>
    public string Status { get => _status; private set { _status = value; Raise(); } }

    public bool IsIdle => !_busy && !_page.Working;

    public Visibility BusyVisibility => _busy ? Visibility.Visible : Visibility.Collapsed;

    public bool DetectIdle => !_detecting;

    public Visibility SearchBusyVisibility =>
        _searchesRunning > 0 || _detecting ? Visibility.Visible : Visibility.Collapsed;

    public string ResultsTitle { get => _resultsTitle; private set { _resultsTitle = value; Raise(); } }

    public Visibility ResultsVisibility => _resultsOpen ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Names offered by the "Category" box.</summary>
    public List<string> CategoryNames { get => _categoryNames; private set { _categoryNames = value; Raise(); } }

    /// <summary>Category chosen or typed in the "Category" box: the added apps go there.</summary>
    public string TargetCategory { get => _targetCategory; set { _targetCategory = value ?? ""; Raise(); } }

    public string NewCategoryName { get => _newCategoryName; set { _newCategoryName = value ?? ""; Raise(); } }

    public string SearchText
    {
        get => _searchText;
        set
        {
            _searchText = value ?? "";
            Raise();
            OnSearchTextChanged();
        }
    }

    private void SetBusy(bool busy, string status)
    {
        _busy = busy;
        Status = status;
        Raise(nameof(IsIdle));
        Raise(nameof(BusyVisibility));
    }

    private void RaiseSearchBusy()
    {
        Raise(nameof(SearchBusyVisibility));
        Raise(nameof(DetectIdle));
    }

    // ---------- List of apps and categories ----------

    private static Profile? TryLoadProfile()
    {
        try
        {
            return ProfileService.Load();
        }
        catch
        {
            // An unreadable profile is treated as missing.
            return null;
        }
    }

    /// <summary>Reads the categories and apps saved in the profile.</summary>
    public void LoadFromProfile()
    {
        _loadingApps = true;
        try
        {
            foreach (AppRowViewModel row in AllApps)
            {
                row.PropertyChanged -= OnAppRowChanged;
            }

            Categories.Clear();

            Profile profile = TryLoadProfile() ?? new Profile();
            if (AppCatalog.EnsureInitialized(profile))
            {
                // First opening: the catalog of recommended apps goes into the profile.
                ProfileService.Save(profile);
            }

            foreach (string name in profile.AppCategories)
            {
                Categories.Add(new AppCategoryViewModel(name));
            }

            foreach (ProfileApp app in profile.Apps)
            {
                string categoryName = string.IsNullOrWhiteSpace(app.Category) ? AppCatalog.OtherCategory : app.Category;
                AppCategoryViewModel category = FindCategory(categoryName) ?? AddCategory(categoryName);
                AddRow(category, app.Id, app.Name, app.Selected, app.Location);
            }
        }
        catch (Exception ex)
        {
            _page.ShowMessage("Reading the list failed", ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            _loadingApps = false;
        }

        ApplyInstalledState();
        UpdateCategoryChoices();
        UpdateSelectionSummary();
    }

    private AppCategoryViewModel? FindCategory(string name) =>
        Categories.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    private AppCategoryViewModel AddCategory(string name)
    {
        var category = new AppCategoryViewModel(name);
        Categories.Add(category);
        return category;
    }

    private AppRowViewModel AddRow(AppCategoryViewModel category, string id, string name, bool selected, string location = "")
    {
        var row = new AppRowViewModel(id, name, selected, category.Name, location);
        row.PropertyChanged += OnAppRowChanged;
        category.Apps.Add(row);
        return row;
    }

    private void OnAppRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_loadingApps && e.PropertyName is nameof(AppRowViewModel.IsSelected) or nameof(AppRowViewModel.Location))
        {
            SaveApps();
            UpdateSelectionSummary();
        }
    }

    private void SaveApps()
    {
        try
        {
            Profile profile = TryLoadProfile() ?? new Profile();

            profile.AppCategories.Clear();
            profile.AppCategories.AddRange(Categories.Select(c => c.Name));

            profile.Apps.Clear();
            profile.Apps.AddRange(AllApps.Select(a => new ProfileApp(a.Id, a.Name, a.IsSelected, a.Category, a.Location)));

            profile.HasAppCatalog = true;
            ProfileService.Save(profile);
        }
        catch (Exception ex)
        {
            _page.ShowMessage("Saving the list failed", ex.Message, InfoBarSeverity.Error);
        }
    }

    /// <summary>Updates the names in the "Category" box keeping the current text.</summary>
    private void UpdateCategoryChoices()
    {
        string current = _targetCategory.Trim();
        List<string> names = Categories.Select(c => c.Name).ToList();

        CategoryNames = names;

        // Raised again even when unchanged: replacing the items can clear the box text.
        TargetCategory = current.Length > 0 ? current : names.FirstOrDefault() ?? "";
    }

    /// <summary>Writes next to the buttons how many apps are selected, when no operation is in progress.</summary>
    private void UpdateSelectionSummary()
    {
        if (_page.Working || _busy)
        {
            return;
        }

        int selected = AllApps.Count(a => a.IsSelected);
        Status = selected switch
        {
            0 => "",
            1 => "1 app selected",
            _ => selected + " apps selected",
        };
    }

    private string ChosenCategory()
    {
        string typed = _targetCategory.Trim();
        return typed.Length > 0 ? typed : Categories.FirstOrDefault()?.Name ?? AppCatalog.OtherCategory;
    }

    /// <summary>Adds an app to a category (creating it if needed). False if already in the list or the ID is not valid.</summary>
    private bool AddApp(string id, string name, string categoryName)
    {
        if (!WingetService.IsValidId(id) || AllApps.Any(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        AppCategoryViewModel category = FindCategory(categoryName) ?? AddCategory(categoryName);

        // An app not yet installed is added already selected, ready for "Install selected".
        bool installed = _page.InstalledIds != null && _page.InstalledIds.Contains(id);
        AppRowViewModel row = AddRow(category, id, name, !installed);
        SetInstalledState(row);
        return true;
    }

    [RelayCommand]
    private void CreateCategory()
    {
        string name = _newCategoryName.Trim();
        if (name.Length == 0)
        {
            _page.ShowMessage("Name missing", "Type the name of the new category.", InfoBarSeverity.Warning);
            return;
        }

        if (FindCategory(name) != null)
        {
            _page.ShowMessage("Category already exists", "A category with this name already exists.", InfoBarSeverity.Informational);
            return;
        }

        AddCategory(name);
        NewCategoryName = "";
        SaveApps();
        UpdateCategoryChoices();

        // The new category becomes the one the next added apps go into.
        TargetCategory = name;
        _page.IsMessageOpen = false;
    }

    [RelayCommand]
    private async Task DeleteCategoryAsync(AppCategoryViewModel? category)
    {
        if (category is null)
        {
            return;
        }

        if (category.Apps.Count > 0)
        {
            bool confirmed = await Dialogs.ConfirmAsync(
                "Delete the category \"" + category.Name + "\"?",
                "Its " + category.Apps.Count + " apps will be removed from the list. They are not uninstalled from the PC.",
                "Delete");

            if (!confirmed)
            {
                return;
            }
        }

        foreach (AppRowViewModel row in category.Apps)
        {
            row.PropertyChanged -= OnAppRowChanged;
        }

        Categories.Remove(category);
        SaveApps();
        UpdateCategoryChoices();
        UpdateSelectionSummary();
    }

    [RelayCommand]
    private async Task RemoveSelectedAsync()
    {
        List<AppRowViewModel> targets = AllApps.Where(a => a.IsSelected).ToList();
        if (targets.Count == 0)
        {
            _page.ShowMessage("No app selected", "Tick the apps to remove from the list.", InfoBarSeverity.Informational);
            return;
        }

        bool confirmed = await Dialogs.ConfirmAsync(
            "Remove " + targets.Count + " apps from the list?",
            ListNames(targets.Select(t => t.Name).ToList()) + "\n\nThey are not uninstalled from the PC.",
            "Remove");

        if (!confirmed)
        {
            return;
        }

        foreach (AppRowViewModel row in targets)
        {
            row.PropertyChanged -= OnAppRowChanged;
            FindCategory(row.Category)?.Apps.Remove(row);
        }

        SaveApps();
        UpdateSelectionSummary();
    }

    [RelayCommand]
    private void SetLocation(AppRowViewModel? row)
    {
        if (row is null)
        {
            return;
        }

        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Install folder for " + row.Name,
            Multiselect = false,
        };

        if (row.Location.Length > 0 && System.IO.Directory.Exists(row.Location))
        {
            dialog.InitialDirectory = row.Location;
        }

        if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            return;
        }

        string folder = dialog.FolderName.TrimEnd('\\');
        if (folder.Contains('"') || !System.IO.Path.IsPathRooted(folder))
        {
            _page.ShowMessage("Invalid folder", "Choose a folder on a drive of this PC.", InfoBarSeverity.Warning);
            return;
        }

        row.Location = folder;
    }

    [RelayCommand]
    private void ClearLocation(AppRowViewModel? row)
    {
        if (row != null)
        {
            row.Location = "";
        }
    }

    private static string ListNames(List<string> names)
    {
        string list = string.Join("\n", names.Take(15).Select(n => "•  " + n));
        return names.Count > 15 ? list + "\n... and " + (names.Count - 15) : list;
    }

    // ---------- Installed state ----------

    [RelayCommand]
    private async Task RefreshAsync() => await RefreshInstalledAsync();

    /// <summary>Reads which apps are installed and marks the rows.</summary>
    public async Task RefreshInstalledAsync()
    {
        if (!_page.WingetReady)
        {
            return;
        }

        SetBusy(true, "Reading installed apps...");
        try
        {
            _page.InstalledIds = await WingetService.GetInstalledIdsAsync();
            ApplyInstalledState();
        }
        finally
        {
            SetBusy(false, _page.InstalledIds is null ? "App state could not be read." : "");
            if (_page.InstalledIds != null)
            {
                UpdateSelectionSummary();
            }
        }
    }

    private void ApplyInstalledState()
    {
        foreach (AppRowViewModel row in AllApps)
        {
            SetInstalledState(row);
        }
    }

    private void SetInstalledState(AppRowViewModel row)
    {
        if (_page.InstalledIds is null)
        {
            row.IsInstalled = false;
            row.Status = "";
            return;
        }

        row.IsInstalled = _page.InstalledIds.Contains(row.Id);
        row.Status = row.IsInstalled ? "Installed" : "Not installed";
    }

    // ---------- Installing the list ----------

    [RelayCommand]
    private async Task InstallAsync()
    {
        if (_page.Working || !_page.RequireWinget("Installing requires winget."))
        {
            return;
        }

        List<AppRowViewModel> targets = AllApps.Where(a => a.IsSelected && !a.IsInstalled).ToList();
        if (targets.Count == 0)
        {
            _page.ShowMessage(
                "Nothing to install",
                "No app selected, or the selected ones are already installed.",
                InfoBarSeverity.Informational);
            return;
        }

        bool confirmed = await Dialogs.ConfirmAsync(
            "Install " + targets.Count + " apps?",
            ListNames(targets.Select(t => t.Name).ToList()) + "\n\nInstallation runs in the background and can take several minutes.",
            "Install");

        if (!confirmed)
        {
            return;
        }

        var failed = new List<string>();
        int done = 0;

        _page.Working = true;
        try
        {
            foreach (AppRowViewModel row in targets)
            {
                row.Status = "Queued";
            }

            foreach (AppRowViewModel row in targets)
            {
                done++;
                SetBusy(true, "Installing " + done + " of " + targets.Count + ": " + row.Name);
                row.Status = "Installing...";

                (bool ok, string message) = await WingetService.InstallAsync(row.Id, row.Location);
                TweakEngine.LogChange("app." + row.Id, "install", ok ? "succeeded" : "failed: " + message);

                if (!ok)
                {
                    failed.Add(row.Name);
                    row.Status = "Error: " + message;
                    continue;
                }

                _page.InstalledIds?.Add(row.Id);
                row.IsInstalled = true;
                row.Status = "Installed";

                // Not every installer accepts a folder: if nothing is there, tell it.
                if (row.Location.Length > 0 && !HasFiles(row.Location))
                {
                    row.Status = "Installed (the installer ignored the folder)";
                }
            }
        }
        finally
        {
            _page.Working = false;
            SetBusy(false, "");
            UpdateSelectionSummary();
        }

        _page.Uninstall.Invalidate();
        ReportResult(targets.Count - failed.Count, failed);
    }

    private static bool HasFiles(string folder)
    {
        try
        {
            return System.IO.Directory.Exists(folder) && System.IO.Directory.EnumerateFileSystemEntries(folder).Any();
        }
        catch
        {
            return true;
        }
    }

    private void ReportResult(int installed, List<string> failed)
    {
        if (failed.Count == 0)
        {
            _page.ShowMessage("Installation completed", installed + (installed == 1 ? " app." : " apps."), InfoBarSeverity.Success);
        }
        else
        {
            _page.ShowMessage(
                "Installation completed with errors",
                "Failed for: " + string.Join(", ", failed) + ". The reason is shown next to each app.",
                InfoBarSeverity.Warning);
        }
    }

    // ---------- Search and detection ----------

    private void OnSearchTextChanged()
    {
        _searchTimer.Stop();

        if (_searchText.Trim().Length >= 3)
        {
            _searchTimer.Start();
        }
        else if (_resultsFromSearch)
        {
            // Box cleared: the results of the previous search are no longer needed.
            _searchVersion++;
            CloseResults();
        }
    }

    [RelayCommand]
    private async Task SearchNowAsync()
    {
        _searchTimer.Stop();
        await SearchAsync(fromTyping: false);
    }

    /// <summary>
    /// Searches apps with winget. While typing several searches can start:
    /// only the result of the last one is shown, the others are discarded.
    /// </summary>
    private async Task SearchAsync(bool fromTyping)
    {
        string query = _searchText.Trim();
        if (query.Length < (fromTyping ? 3 : 2))
        {
            return;
        }

        if (!_page.WingetReady)
        {
            if (!fromTyping)
            {
                _page.ShowMessage("winget not available", "Searching requires winget.", InfoBarSeverity.Warning);
            }

            return;
        }

        int version = ++_searchVersion;
        _searchesRunning++;
        RaiseSearchBusy();

        try
        {
            List<WingetSearchResult> results = await WingetService.SearchAsync(query);

            if (version != _searchVersion)
            {
                // In the meantime a more recent search has started.
                return;
            }

            _resultsFromSearch = true;
            ShowResults(
                results,
                results.Count == 0
                    ? "No app found for \"" + query + "\""
                    : "Results for \"" + query + "\": tick the ones to add");
            _page.IsMessageOpen = false;
        }
        catch (Exception ex)
        {
            if (version == _searchVersion && !fromTyping)
            {
                _page.ShowMessage("Search failed", ex.Message, InfoBarSeverity.Error);
            }
        }
        finally
        {
            _searchesRunning = Math.Max(0, _searchesRunning - 1);
            RaiseSearchBusy();
        }
    }

    [RelayCommand]
    private async Task DetectAsync()
    {
        if (!_page.RequireWinget("Detection requires winget."))
        {
            return;
        }

        _searchTimer.Stop();
        _searchVersion++;
        _detecting = true;
        RaiseSearchBusy();

        try
        {
            List<WingetSearchResult> installed = await WingetService.GetInstalledAppsAsync();

            if (installed.Count == 0)
            {
                CloseResults();
                _page.ShowMessage("Detection failed", "winget did not return the list of installed apps.", InfoBarSeverity.Warning);
                return;
            }

            // The state of the rows is updated with what has just been read.
            _page.InstalledIds = new HashSet<string>(installed.Select(a => a.Id), StringComparer.OrdinalIgnoreCase);
            ApplyInstalledState();

            var known = new HashSet<string>(AllApps.Select(a => a.Id), StringComparer.OrdinalIgnoreCase);
            List<WingetSearchResult> missing = installed.Where(a => !known.Contains(a.Id)).ToList();

            if (missing.Count == 0)
            {
                CloseResults();
                _page.ShowMessage("No new apps", "All the installed apps that winget recognizes are already in your list.", InfoBarSeverity.Success);
            }
            else
            {
                _resultsFromSearch = false;
                ShowResults(missing, missing.Count + " installed apps not yet in the list: tick the ones to add");
                _page.IsMessageOpen = false;
            }
        }
        catch (Exception ex)
        {
            _page.ShowMessage("Detection failed", ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            _detecting = false;
            RaiseSearchBusy();
        }
    }

    private void ShowResults(List<WingetSearchResult> results, string title)
    {
        Results.Clear();
        foreach (WingetSearchResult result in results)
        {
            Results.Add(new ResultRowViewModel(result));
        }

        ResultsTitle = title;
        _resultsOpen = true;
        Raise(nameof(ResultsVisibility));
    }

    [RelayCommand]
    private void CloseResults()
    {
        Results.Clear();
        _resultsFromSearch = false;
        _resultsOpen = false;
        Raise(nameof(ResultsVisibility));
    }

    [RelayCommand]
    private void SelectAllResults()
    {
        // If they are all already ticked, the button deselects them.
        bool target = Results.Any(r => !r.IsSelected);
        foreach (ResultRowViewModel row in Results)
        {
            row.IsSelected = target;
        }
    }

    [RelayCommand]
    private void AddResults()
    {
        List<ResultRowViewModel> chosen = Results.Where(r => r.IsSelected).ToList();
        if (chosen.Count == 0)
        {
            _page.ShowMessage("No app selected", "Tick the apps to add.", InfoBarSeverity.Informational);
            return;
        }

        string categoryName = ChosenCategory();
        int added = 0;

        _loadingApps = true;
        try
        {
            foreach (ResultRowViewModel row in chosen)
            {
                if (AddApp(row.Result.Id, row.Result.Name, categoryName))
                {
                    added++;
                }

                Results.Remove(row);
            }
        }
        finally
        {
            _loadingApps = false;
        }

        SaveApps();
        UpdateCategoryChoices();
        UpdateSelectionSummary();

        if (Results.Count == 0)
        {
            CloseResults();
        }

        int skipped = chosen.Count - added;
        _page.ShowMessage(
            added == 1 ? "1 app added to \"" + categoryName + "\"" : added + " apps added to \"" + categoryName + "\"",
            skipped > 0 ? skipped + " were already in the list." : "",
            InfoBarSeverity.Success);
    }

    /// <summary>Installs the ticked search results straight away, without putting them in a category.</summary>
    [RelayCommand]
    private async Task InstallResultsAsync()
    {
        if (_page.Working || !_page.RequireWinget("Installing requires winget."))
        {
            return;
        }

        List<ResultRowViewModel> chosen = Results.Where(r => r.IsSelected).ToList();
        if (chosen.Count == 0)
        {
            _page.ShowMessage("No app selected", "Tick the apps to install.", InfoBarSeverity.Informational);
            return;
        }

        // The apps that are already installed are skipped.
        List<ResultRowViewModel> targets = chosen
            .Where(r => _page.InstalledIds is null || !_page.InstalledIds.Contains(r.Result.Id))
            .ToList();
        if (targets.Count == 0)
        {
            _page.ShowMessage("Nothing to install", "The selected apps are already installed.", InfoBarSeverity.Informational);
            return;
        }

        bool confirmed = await Dialogs.ConfirmAsync(
            "Install " + targets.Count + (targets.Count == 1 ? " app?" : " apps?"),
            ListNames(targets.Select(t => t.Name).ToList())
                + "\n\nThey are not added to your list. Installation runs in the background and can take several minutes.",
            "Install");

        if (!confirmed)
        {
            return;
        }

        var failed = new List<string>();
        var installed = new List<ResultRowViewModel>();
        int done = 0;

        _page.Working = true;
        try
        {
            foreach (ResultRowViewModel row in targets)
            {
                row.Status = "Queued";
            }

            foreach (ResultRowViewModel row in targets)
            {
                done++;
                SetBusy(true, "Installing " + done + " of " + targets.Count + ": " + row.Name);
                row.Status = "Installing...";

                (bool ok, string message) = await WingetService.InstallAsync(row.Result.Id);
                TweakEngine.LogChange("app." + row.Result.Id, "install", ok ? "succeeded" : "failed: " + message);

                if (ok)
                {
                    installed.Add(row);
                    _page.InstalledIds?.Add(row.Result.Id);
                    row.Status = "Installed";
                }
                else
                {
                    failed.Add(row.Name);
                    row.Status = "Error: " + message;
                }
            }
        }
        finally
        {
            _page.Working = false;
            SetBusy(false, "");
        }

        // Installed apps leave the results; the ones in the list (if any) now show "Installed".
        foreach (ResultRowViewModel row in installed)
        {
            Results.Remove(row);
        }

        ApplyInstalledState();
        UpdateSelectionSummary();
        _page.Uninstall.Invalidate();

        if (Results.Count == 0)
        {
            CloseResults();
        }

        ReportResult(installed.Count, failed);
    }
}
