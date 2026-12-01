using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.Input;
using WinTune.Core;
using WinTune.Views;
using Wpf.Ui.Controls;

namespace WinTune.ViewModels;

/// <summary>
/// A page of optimizations (Performance, Privacy & security, Personalization): the tweak cards grouped by category,
/// state filters, "Apply recommended" and, on Performance, the one-time actions.
/// </summary>
public sealed partial class OptimizationsPageViewModel : PageViewModel
{
    // Filters: only the one-time actions, switches on or off, entries not as recommended, risky entries.
    private const string ActionsFilter = "__actions";
    private const string OnFilter = "__on";
    private const string OffFilter = "__off";
    private const string RecommendedFilter = "__rec";
    private const string RiskFilter = "__risk";

    private readonly List<TweakGroup> _allGroups = new();
    private readonly bool _showActions;
    private readonly Action<string> _onError;

    private string? _filter;
    private List<TweakGroup> _groups;
    private bool _applying;
    private bool _actionsBusy;
    private string _actionsStatus = "";

    public OptimizationsPageViewModel(string title, string? description, string[]? categories, bool showActions)
    {
        Title = title;
        Description = description ?? "Each switch shows the current state and can be undone. Expand a card for the details.";
        _showActions = showActions;

        // Categories appear in the order set by the catalog; inside each category the order of the entries applies.
        foreach (IGrouping<string, Tweak> category in TweakCatalog.All
            .Where(t => !t.Hidden && (categories is null || categories.Contains(t.Category)))
            .GroupBy(t => t.Category)
            .OrderBy(g => CategoryIndex(g.Key)))
        {
            // Entries missing on this PC stay visible but disabled, at the end of their group.
            List<TweakViewModel> rows = category
                .Select(TweakViewModel.Create)
                .OrderBy(row => row.IsSupported ? 0 : 1)
                .ToList();
            Items.AddRange(rows);
            _allGroups.Add(new TweakGroup(category.Key, rows));
        }

        _groups = _allGroups;

        var filters = new List<FilterOption>
        {
            new("All", null, true),
            new("On", OnFilter, false),
            new("Off", OffFilter, false),
            new("Not as recommended", RecommendedFilter, false),
            new("Caution and advanced", RiskFilter, false),
        };
        if (showActions)
        {
            filters.Add(new FilterOption("Actions", ActionsFilter, false));
        }

        Filters = filters;
        _onError = message => ShowMessage("Change failed", message, InfoBarSeverity.Error);

        RefreshAll();
    }

    public string Title { get; }

    public string Description { get; }

    /// <summary>Every card of the page, in display order.</summary>
    public List<TweakViewModel> Items { get; } = new();

    public IReadOnlyList<FilterOption> Filters { get; }

    /// <summary>The groups shown, with only the cards that match the filter.</summary>
    public List<TweakGroup> Groups { get => _groups; private set { _groups = value; Raise(); } }

    public Visibility EmptyVisibility => _groups.Count == 0 && _filter != ActionsFilter ? Visibility.Visible : Visibility.Collapsed;

    // Actions are seen with "All" and with their own filter.
    public Visibility ActionsVisibility =>
        _showActions && (_filter is null || _filter == ActionsFilter) ? Visibility.Visible : Visibility.Collapsed;

    private static int CategoryIndex(string category)
    {
        for (int i = 0; i < TweakCatalog.CategoryOrder.Count; i++)
        {
            if (TweakCatalog.CategoryOrder[i] == category)
            {
                return i;
            }
        }

        return int.MaxValue;
    }

    // ---------- Page life ----------

    /// <summary>The events are static: the page hooks up only while visible, otherwise it would never be freed.</summary>
    public void Activate()
    {
        TweakViewModel.ErrorOccurred -= _onError;
        TweakViewModel.ErrorOccurred += _onError;

        // Some entries touch the same settings as others: after every change everything is read again.
        TweakViewModel.Changed -= RefreshAll;
        TweakViewModel.Changed += RefreshAll;

        RefreshAll();
    }

    public void Deactivate()
    {
        TweakViewModel.ErrorOccurred -= _onError;
        TweakViewModel.Changed -= RefreshAll;
    }

    private void RefreshAll()
    {
        foreach (TweakViewModel item in Items)
        {
            item.Refresh();
        }

        // The state filters depend on the values just read.
        if (_filter is not null)
        {
            ApplyFilter();
        }
    }

    [RelayCommand]
    private void Refresh()
    {
        RefreshAll();
        HideMessage();
    }

    // ---------- Filters ----------

    [RelayCommand]
    private void SelectFilter(FilterOption? option)
    {
        if (option is null)
        {
            return;
        }

        // Only one filter active at a time.
        foreach (FilterOption filter in Filters)
        {
            filter.IsSelected = ReferenceEquals(filter, option);
        }

        _filter = option.Value;
        ApplyFilter();
    }

    /// <summary>Back to "All", so every card is in the list (used before highlighting one).</summary>
    public void ShowAll() => SelectFilter(Filters[0]);

    private void ApplyFilter()
    {
        Func<TweakViewModel, bool> match = _filter switch
        {
            OnFilter => t => t is ToggleTweakViewModel { IsKnownOn: true },
            OffFilter => t => t is ToggleTweakViewModel { IsKnownOn: false, IsSupported: true },
            RecommendedFilter => t => t.IsSupported && t.DiffersFromRecommended,
            RiskFilter => t => t.Tweak.Risk != TweakRisk.Safe,
            ActionsFilter => _ => false,
            _ => _ => true,
        };

        Groups = _filter is null
            ? _allGroups
            : _allGroups
                .Select(g => new TweakGroup(g.Name, g.Items.Where(match).ToList()))
                .Where(g => g.Items.Count > 0)
                .ToList();

        Raise(nameof(EmptyVisibility));
        Raise(nameof(ActionsVisibility));
    }

    // ---------- Apply recommended ----------

    public bool ApplyIdle => !_applying;

    public Visibility ApplyBusyVisibility => _applying ? Visibility.Visible : Visibility.Collapsed;

    private void SetApplying(bool applying)
    {
        _applying = applying;
        Raise(nameof(ApplyIdle));
        Raise(nameof(ApplyBusyVisibility));
    }

    [RelayCommand]
    private async Task ApplyRecommendedAsync()
    {
        // Only the entries with a recommended value that differs from the current one.
        var pending = new List<(Tweak Tweak, string Value)>();
        foreach (TweakViewModel item in Items)
        {
            string? recommended = item.Tweak.Recommended;
            if (recommended is null || !item.IsSupported)
            {
                continue;
            }

            string? current = TweakEngine.SafeRead(item.Tweak);
            if (!string.Equals(current, recommended, StringComparison.OrdinalIgnoreCase))
            {
                pending.Add((item.Tweak, recommended));
            }
        }

        if (pending.Count == 0)
        {
            ShowMessage("No change needed", "All recommended settings are already applied.", InfoBarSeverity.Success);
            return;
        }

        string list = string.Join("\n", pending.Take(14).Select(p => "•  " + p.Tweak.Title + ": " + p.Tweak.DisplayValue(p.Value)));
        if (pending.Count > 14)
        {
            list += "\n... and " + (pending.Count - 14);
        }

        // Privacy and services are the most invasive changes: a restore point first is advisable.
        bool invasive = pending.Any(p => p.Tweak.Category == TweakCatalog.Privacy || p.Tweak.Risk != TweakRisk.Safe);

        (bool confirmed, bool restorePoint) = await Dialogs.ConfirmWithOptionAsync(
            "Apply the recommended settings?",
            "This will change " + pending.Count + " settings:\n\n" + list,
            "Apply",
            "Create a restore point first",
            invasive);

        if (!confirmed)
        {
            return;
        }

        SetApplying(true);
        var errors = new List<string>();
        var previous = new List<(Tweak Tweak, string Value)>();
        try
        {
            if (restorePoint)
            {
                ShowMessage("Creating a restore point...", "", InfoBarSeverity.Informational);
                (bool ok, string message) = await RestorePointService.CreateAsync("WinTune, before recommended settings");
                if (!ok)
                {
                    bool goOn = await Dialogs.ConfirmAsync("Restore point not created", message + "\n\nApply the settings anyway?", "Apply");
                    if (!goOn)
                    {
                        HideMessage();
                        return;
                    }
                }
            }

            await Task.Run(() =>
            {
                foreach ((Tweak tweak, string value) in pending)
                {
                    try
                    {
                        string? before = TweakEngine.SafeRead(tweak);
                        TweakEngine.Apply(tweak, value);
                        if (before is not null)
                        {
                            previous.Add((tweak, before));
                        }
                    }
                    catch (Exception ex)
                    {
                        errors.Add(tweak.Title + ": " + ex.Message);
                    }
                }
            });
        }
        finally
        {
            SetApplying(false);
        }

        RefreshAll();

        if (previous.Count > 0)
        {
            Notices.ShowUndo("Recommended settings applied", previous.Count + " settings changed.", async () =>
            {
                await Task.Run(() =>
                {
                    foreach ((Tweak tweak, string value) in previous)
                    {
                        try
                        {
                            TweakEngine.Apply(tweak, value);
                        }
                        catch
                        {
                            // A setting that cannot go back stays as it is; History & restore shows it.
                        }
                    }
                });
                RefreshAll();
                ShowMessage("Recommended settings undone", previous.Count + " settings put back.", InfoBarSeverity.Success);
            });
        }

        if (errors.Count == 0)
        {
            HideMessage();
        }
        else
        {
            ShowMessage("Some changes failed", string.Join("\n", errors), InfoBarSeverity.Error);
        }
    }

    [RelayCommand]
    private async Task RestartExplorerAsync()
    {
        bool confirmed = await Dialogs.ConfirmAsync(
            "Restart File Explorer?",
            "The taskbar and the folder windows close and reopen after a few seconds.",
            "Restart");

        if (!confirmed)
        {
            return;
        }

        try
        {
            await Task.Run(ExplorerUtil.Restart);
            ShowMessage("File Explorer restarted", "", InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ShowMessage("Restart failed", ex.Message, InfoBarSeverity.Error);
        }
    }

    // ---------- One-time actions ----------

    public bool ActionsIdle => !_actionsBusy;

    public Visibility ActionsBusyVisibility => _actionsBusy ? Visibility.Visible : Visibility.Collapsed;

    public string ActionsStatus { get => _actionsStatus; private set { _actionsStatus = value; Raise(); } }

    private void SetActionsBusy(bool busy, string status)
    {
        _actionsBusy = busy;
        ActionsStatus = status;
        Raise(nameof(ActionsIdle));
        Raise(nameof(ActionsBusyVisibility));
    }

    [RelayCommand]
    private async Task CreateRestorePointAsync()
    {
        SetActionsBusy(true, "Creating the restore point...");
        try
        {
            (bool ok, string message) = await RestorePointService.CreateAsync("WinTune " + DateTime.Now.ToString("dd/MM/yyyy HH:mm"));
            ShowMessage(
                ok ? "Restore point created" : "Restore point not created",
                ok ? "" : message,
                ok ? InfoBarSeverity.Success : InfoBarSeverity.Error);
        }
        catch (Exception ex)
        {
            ShowMessage("Restore point not created", ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            SetActionsBusy(false, "");
        }
    }

    [RelayCommand]
    private async Task DeleteTempAsync()
    {
        bool confirmed = await Dialogs.ConfirmAsync(
            "Delete temporary files?",
            "The user temporary folder and the Windows one are emptied. Files in use are skipped.",
            "Delete");

        if (!confirmed)
        {
            return;
        }

        SetActionsBusy(true, "Deleting temporary files...");
        try
        {
            long freed = await CleanupService.CleanAsync(CleanupService.UserTemp);
            freed += await CleanupService.CleanAsync(CleanupService.WindowsTemp);

            TweakEngine.LogChange("cleanup.disk", "temporary files", CleanupService.FormatSize(freed) + " freed");
            ShowMessage("Temporary files deleted", CleanupService.FormatSize(freed) + " freed.", InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ShowMessage("Deletion failed", ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            SetActionsBusy(false, "");
        }
    }

    [RelayCommand]
    private async Task WindowsCleanupAsync()
    {
        bool confirmed = await Dialogs.ConfirmAsync(
            "Start Windows Disk Cleanup?",
            "A window opens that runs Disk Cleanup and then the Windows component cleanup. It can take quite a few minutes.\n\nAfterwards, the Windows updates already installed can no longer be uninstalled.",
            "Start");

        if (!confirmed)
        {
            return;
        }

        try
        {
            string drive = Environment.GetEnvironmentVariable("SystemDrive") ?? "C:";

            Process.Start(new ProcessStartInfo(
                ProcessRunner.SystemTool("cmd.exe"),
                "/k cleanmgr.exe /d " + drive + " /VERYLOWDISK & Dism.exe /Online /Cleanup-Image /StartComponentCleanup /ResetBase")
            {
                UseShellExecute = true,
            })?.Dispose();

            TweakEngine.LogChange("cleanup.windows", null, "started");
        }
        catch (Exception ex)
        {
            ShowMessage("Start failed", ex.Message, InfoBarSeverity.Error);
        }
    }

    [RelayCommand]
    private async Task RemoveWidgetsAsync()
    {
        bool confirmed = await Dialogs.ConfirmAsync(
            "Uninstall the widgets?",
            "The Windows 11 widgets components are removed and the taskbar restarts. To get them back they must be reinstalled from the Microsoft Store.\n\nIf you only want to turn them off, use the \"Widget\" switch.",
            "Uninstall");

        if (!confirmed)
        {
            return;
        }

        try
        {
            ProcessRunner.StartVisiblePowerShell(
                "$ErrorActionPreference = 'Continue'\n" +
                "Write-Host 'Removing the widgets...'\n" +
                "Get-Process *Widget* -ErrorAction SilentlyContinue | Stop-Process -Force\n" +
                "Get-AppxPackage Microsoft.WidgetsPlatformRuntime -AllUsers | Remove-AppxPackage -AllUsers\n" +
                "Get-AppxPackage MicrosoftWindows.Client.WebExperience -AllUsers | Remove-AppxPackage -AllUsers\n" +
                "Stop-Process -Name explorer -Force\n" +
                "Write-Host 'Done.' -ForegroundColor Green\n" +
                "Read-Host 'Press Enter to close'");

            TweakEngine.LogChange("widget", null, "uninstalled");
        }
        catch (Exception ex)
        {
            ShowMessage("Start failed", ex.Message, InfoBarSeverity.Error);
        }
    }

    [RelayCommand]
    private async Task RemoveOneDriveAsync()
    {
        // If Desktop, Documents or Pictures are inside OneDrive, removing it would make them unreachable.
        const string shellFolders = @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders";
        var redirected = new List<string>();
        foreach (string name in new[] { "Desktop", "Personal", "My Pictures" })
        {
            string? path = RegistryUtil.GetString(Microsoft.Win32.RegistryHive.CurrentUser, shellFolders, name);
            if (path is not null && path.Contains("OneDrive", StringComparison.OrdinalIgnoreCase))
            {
                redirected.Add(name == "Personal" ? "Documents" : name == "My Pictures" ? "Pictures" : name);
            }
        }

        if (redirected.Count > 0)
        {
            await Dialogs.InfoAsync(
                "OneDrive is still in use",
                "Your " + string.Join(", ", redirected) + " folder(s) are stored in OneDrive. "
                + "Move them back to a local folder first (right-click the folder, Properties, Location), then try again.");
            return;
        }

        bool confirmed = await Dialogs.ConfirmAsync(
            "Uninstall OneDrive?",
            "OneDrive is closed and uninstalled. The files in your OneDrive folder are not deleted, but they stop syncing and anything only stored online stays online.\n\nYou can reinstall it later from the Microsoft Store or with winget.",
            "Uninstall");

        if (!confirmed)
        {
            return;
        }

        try
        {
            ProcessRunner.StartVisiblePowerShell(
                "$ErrorActionPreference = 'Continue'\n" +
                "Write-Host 'Removing OneDrive...'\n" +
                "Stop-Process -Name OneDrive -Force -ErrorAction SilentlyContinue\n" +
                "Start-Sleep -Seconds 2\n" +
                "$setups = @(\"$env:SystemRoot\\SysWOW64\\OneDriveSetup.exe\", \"$env:SystemRoot\\System32\\OneDriveSetup.exe\", \"$env:LOCALAPPDATA\\Microsoft\\OneDrive\\OneDriveSetup.exe\")\n" +
                "foreach ($s in $setups) { if (Test-Path $s) { Write-Host ('Running ' + $s); Start-Process $s -ArgumentList '/uninstall' -Wait } }\n" +
                "winget uninstall -e --id Microsoft.OneDrive --silent --accept-source-agreements 2>$null\n" +
                "Remove-Item \"$env:LOCALAPPDATA\\Microsoft\\OneDrive\" -Recurse -Force -ErrorAction SilentlyContinue\n" +
                "Remove-Item \"$env:ProgramData\\Microsoft OneDrive\" -Recurse -Force -ErrorAction SilentlyContinue\n" +
                "Write-Host 'The files in your OneDrive folder were not touched.'\n" +
                "Write-Host 'Done.' -ForegroundColor Green\n" +
                "Read-Host 'Press Enter to close'");

            TweakEngine.LogChange("onedrive", null, "uninstalled");
        }
        catch (Exception ex)
        {
            ShowMessage("Start failed", ex.Message, InfoBarSeverity.Error);
        }
    }
}
