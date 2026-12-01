using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.Input;
using WinTune.Core;
using WinTune.Views;
using Wpf.Ui.Controls;

namespace WinTune.ViewModels.Apps;

/// <summary>Uninstall tab: every installed program, with a tick, a filter and the uninstall button.</summary>
public sealed partial class UninstallSectionViewModel : ObservableObject
{
    private readonly AppsPageViewModel _page;

    // All the installed apps, and the ones that match the filter (the ticks live in the first list).
    private readonly List<UninstallRowViewModel> _all = new();
    private string _filter = "";
    private string _count = "";
    private string _status = "";
    private bool _busy;
    private bool _loaded;

    public UninstallSectionViewModel(AppsPageViewModel page)
    {
        _page = page;

        // While another winget operation runs (install, update), the uninstall button waits.
        _page.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppsPageViewModel.Working))
            {
                Raise(nameof(IsIdle));
            }
        };
    }

    public ObservableCollection<UninstallRowViewModel> Shown { get; } = new();

    public string Filter
    {
        get => _filter;
        set
        {
            _filter = value ?? "";
            Raise();
            ApplyFilter();
        }
    }

    public string CountText { get => _count; private set { _count = value; Raise(); } }

    public string Status { get => _status; private set { _status = value; Raise(); } }

    public bool IsIdle => !_busy && !_page.Working;

    public Visibility BusyVisibility => _busy ? Visibility.Visible : Visibility.Collapsed;

    private void SetBusy(bool busy, string status)
    {
        _busy = busy;
        Status = status;
        Raise(nameof(IsIdle));
        Raise(nameof(BusyVisibility));
    }

    /// <summary>The list is slow to read: it is loaded the first time the tab is opened.</summary>
    public async Task LoadOnceAsync()
    {
        if (!_loaded && _page.WingetReady)
        {
            _loaded = true;
            await LoadAsync();
        }
    }

    /// <summary>New apps were installed: the list is read again the next time the tab opens.</summary>
    public void Invalidate() => _loaded = false;

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    public async Task LoadAsync()
    {
        if (_page.Working)
        {
            return;
        }

        if (!_page.WingetReady)
        {
            CountText = "winget not available: cannot read the installed apps.";
            return;
        }

        SetBusy(true, "Reading installed apps...");
        try
        {
            List<WingetSearchResult> apps = await WingetService.GetAllInstalledAsync();

            // Keep the ticks the user already made.
            var ticked = new HashSet<string>(_all.Where(r => r.IsSelected).Select(r => r.Id), StringComparer.OrdinalIgnoreCase);

            _all.Clear();
            foreach (WingetSearchResult app in apps)
            {
                var row = new UninstallRowViewModel(app) { IsSelected = ticked.Contains(app.Id) };
                row.PropertyChanged += (_, _) => UpdateSummary();
                _all.Add(row);
            }

            ApplyFilter();
            if (apps.Count == 0)
            {
                CountText = "Could not read the installed apps.";
            }
        }
        finally
        {
            SetBusy(false, "");
        }
    }

    private void ApplyFilter()
    {
        string filter = _filter.Trim();
        Shown.Clear();
        foreach (UninstallRowViewModel row in _all)
        {
            if (filter.Length == 0
                || row.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
                || row.Id.Contains(filter, StringComparison.CurrentCultureIgnoreCase))
            {
                Shown.Add(row);
            }
        }

        UpdateSummary();
    }

    private void UpdateSummary()
    {
        if (_all.Count == 0)
        {
            return;
        }

        int ticked = _all.Count(r => r.IsSelected);
        CountText = Shown.Count + " of " + _all.Count + " apps" + (ticked > 0 ? "  ·  " + ticked + " selected" : "");
    }

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (UninstallRowViewModel row in _all)
        {
            row.IsSelected = false;
        }
    }

    [RelayCommand]
    private async Task UninstallAsync()
    {
        if (_page.Working || !_page.RequireWinget("Uninstalling requires winget."))
        {
            return;
        }

        List<UninstallRowViewModel> targets = _all.Where(r => r.IsSelected).ToList();
        if (targets.Count == 0)
        {
            _page.ShowMessage("No app selected", "Tick the apps to uninstall.", InfoBarSeverity.Informational);
            return;
        }

        string list = string.Join("\n", targets.Take(15).Select(t => "•  " + t.Name));
        if (targets.Count > 15)
        {
            list += "\n... and " + (targets.Count - 15);
        }

        bool confirmed = await Dialogs.ConfirmAsync(
            "Uninstall " + targets.Count + " apps from the PC?",
            list + "\n\nThis removes the programs from Windows. Some uninstallers may show their own window.",
            "Uninstall");

        if (!confirmed)
        {
            return;
        }

        var failed = new List<string>();
        var removed = new List<UninstallRowViewModel>();
        int done = 0;

        _page.Working = true;
        try
        {
            foreach (UninstallRowViewModel row in targets)
            {
                row.Status = "Queued";
            }

            foreach (UninstallRowViewModel row in targets)
            {
                done++;
                SetBusy(true, "Uninstalling " + done + " of " + targets.Count + ": " + row.Name);
                row.Status = "Uninstalling...";

                (bool ok, string message) = await WingetService.UninstallAsync(row.Id);
                TweakEngine.LogChange("app." + row.Id, "uninstall", ok ? "succeeded" : "failed: " + message);

                if (ok)
                {
                    removed.Add(row);
                    _page.InstalledIds?.Remove(row.Id);
                    row.Status = "Uninstalled";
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

        // Uninstalled apps leave the list; the ones that failed stay, with the reason.
        foreach (UninstallRowViewModel row in removed)
        {
            _all.Remove(row);
        }

        ApplyFilter();
        _page.RaiseInstalledChanged();

        if (failed.Count == 0)
        {
            _page.ShowMessage("Uninstallation completed", targets.Count + " apps.", InfoBarSeverity.Success);
        }
        else
        {
            _page.ShowMessage(
                "Uninstallation completed with errors",
                "Failed for: " + string.Join(", ", failed) + ". The reason is shown next to each app.",
                InfoBarSeverity.Warning);
        }
    }
}
