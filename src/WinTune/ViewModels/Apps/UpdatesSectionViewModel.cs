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

/// <summary>
/// Updates tab: apps with an update available, ignored updates, failed updates and the background notifications.
/// </summary>
public sealed partial class UpdatesSectionViewModel : ObservableObject
{
    private readonly AppsPageViewModel _page;

    // Last "winget upgrade" result and the apps whose updates are ignored (ID and name).
    private List<WingetUpgrade> _all = new();
    private Dictionary<string, string> _ignoredIds = new(StringComparer.OrdinalIgnoreCase);

    private string _status = "Checking for updates...";
    private bool _busy;
    private List<UpgradeFailure> _failures = new();

    // Notifications. True until the state has been read: during that time nothing is saved.
    private bool _loadingBackground = true;
    private bool _notify;
    private int _intervalHours = 6;
    private string _backgroundStatus = "";

    public UpdatesSectionViewModel(AppsPageViewModel page)
    {
        _page = page;
    }

    public ObservableCollection<UpgradeRowViewModel> Upgrades { get; } = new();

    public ObservableCollection<IgnoredUpdateRowViewModel> Ignored { get; } = new();

    public string Status { get => _status; private set { _status = value; Raise(); } }

    public bool IsIdle => !_busy;

    public Visibility BusyVisibility => _busy ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Failed updates with the full reason, which does not fit in the tiles.</summary>
    public List<UpgradeFailure> Failures
    {
        get => _failures;
        private set
        {
            // Always a new list: reassigning the same one would not update the page.
            _failures = value.ToList();
            Raise();
            Raise(nameof(FailuresVisibility));
        }
    }

    public Visibility FailuresVisibility => _failures.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    public string IgnoredHeader => "Ignored updates (" + Ignored.Count + ")";

    public Visibility IgnoredVisibility => Ignored.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    private void SetBusy(bool busy)
    {
        _busy = busy;
        Raise(nameof(IsIdle));
        Raise(nameof(BusyVisibility));
    }

    // ---------- Checking ----------

    [RelayCommand]
    private async Task CheckAsync() => await LoadAsync();

    public async Task LoadAsync()
    {
        if (_page.Working)
        {
            return;
        }

        if (!_page.WingetReady)
        {
            Status = "winget not available: cannot check for updates.";
            return;
        }

        SetBusy(true);
        Status = "Checking for updates...";

        try
        {
            _all = await WingetService.GetUpgradesAsync();
            LoadIgnored();

            Upgrades.Clear();
            Failures = new List<UpgradeFailure>();
            foreach (WingetUpgrade upgrade in _all.Where(u => !_ignoredIds.ContainsKey(u.Id)))
            {
                Upgrades.Add(new UpgradeRowViewModel(upgrade));
            }

            RebuildIgnored();
            UpdateSummary();
        }
        catch (Exception ex)
        {
            Status = "Search failed: " + ex.Message;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void UpdateSummary()
    {
        int ignored = _all.Count(u => _ignoredIds.ContainsKey(u.Id));
        string suffix = ignored == 0 ? "" : ignored == 1 ? " (1 ignored)" : " (" + ignored + " ignored)";

        Status = Upgrades.Count switch
        {
            0 => ignored == 0 ? "All apps are up to date." : "No updates to install" + suffix + ".",
            1 => "1 update available" + suffix + ".",
            _ => Upgrades.Count + " updates available" + suffix + ".",
        };
    }

    [RelayCommand]
    private void SelectAll()
    {
        foreach (UpgradeRowViewModel row in Upgrades)
        {
            row.IsSelected = true;
        }
    }

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (UpgradeRowViewModel row in Upgrades)
        {
            row.IsSelected = false;
        }
    }

    // ---------- Ignored updates ----------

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

    private void LoadIgnored()
    {
        Profile? profile = TryLoadProfile();
        _ignoredIds = profile is null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(profile.IgnoredUpdates, StringComparer.OrdinalIgnoreCase);
    }

    private void SaveIgnored()
    {
        try
        {
            Profile profile = TryLoadProfile() ?? new Profile();

            profile.IgnoredUpdates.Clear();
            foreach (KeyValuePair<string, string> entry in _ignoredIds)
            {
                profile.IgnoredUpdates[entry.Key] = entry.Value;
            }

            ProfileService.Save(profile);
        }
        catch (Exception ex)
        {
            _page.ShowMessage("Saving failed", ex.Message, InfoBarSeverity.Error);
        }
    }

    /// <summary>Rebuilds the list of ignored apps, with the version available right now.</summary>
    private void RebuildIgnored()
    {
        Ignored.Clear();

        foreach (KeyValuePair<string, string> entry in _ignoredIds.OrderBy(e => e.Value, StringComparer.CurrentCultureIgnoreCase))
        {
            WingetUpgrade? upgrade = _all.FirstOrDefault(u => string.Equals(u.Id, entry.Key, StringComparison.OrdinalIgnoreCase));

            Ignored.Add(new IgnoredUpdateRowViewModel(
                entry.Key,
                entry.Value,
                upgrade is null ? "No update at the moment" : "Available: " + upgrade.Current + "  →  " + upgrade.Available));
        }

        Raise(nameof(IgnoredHeader));
        Raise(nameof(IgnoredVisibility));
    }

    [RelayCommand]
    private void IgnoreSelected()
    {
        if (_page.Working)
        {
            return;
        }

        List<UpgradeRowViewModel> targets = Upgrades.Where(u => u.IsSelected).ToList();
        if (targets.Count == 0)
        {
            _page.ShowMessage("No app selected", "Tick the apps whose updates to ignore.", InfoBarSeverity.Informational);
            return;
        }

        foreach (UpgradeRowViewModel row in targets)
        {
            _ignoredIds[row.Id] = row.Name;
            Upgrades.Remove(row);
        }

        SaveIgnored();
        RebuildIgnored();
        UpdateSummary();

        _page.ShowMessage(
            targets.Count == 1 ? "Updates of " + targets[0].Name + " ignored" : "Updates ignored for " + targets.Count + " apps",
            "To re-enable them, open \"Ignored updates\" below the buttons.",
            InfoBarSeverity.Success);
    }

    [RelayCommand]
    private void RestoreIgnored()
    {
        if (_page.Working)
        {
            return;
        }

        List<IgnoredUpdateRowViewModel> targets = Ignored.Where(i => i.IsSelected).ToList();
        if (targets.Count == 0)
        {
            _page.ShowMessage("No app selected", "Tick the apps to re-enable.", InfoBarSeverity.Informational);
            return;
        }

        foreach (IgnoredUpdateRowViewModel row in targets)
        {
            _ignoredIds.Remove(row.Id);

            // If there is a pending update it goes straight back to the list, in alphabetical order.
            WingetUpgrade? upgrade = _all.FirstOrDefault(u => string.Equals(u.Id, row.Id, StringComparison.OrdinalIgnoreCase));
            if (upgrade != null && !Upgrades.Any(u => string.Equals(u.Id, row.Id, StringComparison.OrdinalIgnoreCase)))
            {
                int index = 0;
                while (index < Upgrades.Count
                    && string.Compare(Upgrades[index].Name, upgrade.Name, StringComparison.CurrentCultureIgnoreCase) <= 0)
                {
                    index++;
                }

                Upgrades.Insert(index, new UpgradeRowViewModel(upgrade));
            }
        }

        SaveIgnored();
        RebuildIgnored();
        UpdateSummary();
    }

    // ---------- Updating ----------

    /// <summary>
    /// Updates the ticked apps. Parameter: empty (normal), "interactive", "admin" or "admin-interactive".
    /// </summary>
    [RelayCommand]
    private async Task UpgradeAsync(string? mode)
    {
        bool interactive = mode is "interactive" or "admin-interactive";
        bool asAdministrator = mode is "admin" or "admin-interactive";

        if (_page.Working)
        {
            return;
        }

        List<UpgradeRowViewModel> targets = Upgrades.Where(u => u.IsSelected).ToList();
        if (targets.Count == 0)
        {
            _page.ShowMessage("No app selected", "Tick the apps to update, or press \"Select all\".", InfoBarSeverity.Informational);
            return;
        }

        bool confirmed = await Dialogs.ConfirmAsync(
            targets.Count == 1 ? "Update " + targets[0].Name + "?" : "Update " + targets.Count + " apps?",
            interactive
                ? "For each app its installer window will open: follow the instructions to the end."
                : asAdministrator
                    ? "Runs with administrator rights. Open apps may be closed during the update."
                    : "Runs without administrator rights; if an app needs them, it is reported and you can retry it with \"Update as administrator\". Open apps may be closed during the update.",
            "Update");

        if (!confirmed)
        {
            return;
        }

        var failed = new List<UpgradeFailure>();
        var updated = new List<UpgradeRowViewModel>();
        int done = 0;

        // One winget operation at a time: during updates nothing is installed or uninstalled.
        _page.Working = true;
        SetBusy(true);
        Failures = new List<UpgradeFailure>();

        try
        {
            foreach (UpgradeRowViewModel row in targets)
            {
                row.Status = "Queued";
            }

            foreach (UpgradeRowViewModel row in targets)
            {
                done++;
                Status = "Updating " + done + " of " + targets.Count + ": " + row.Name;
                row.Status = "Updating...";

                (bool ok, string message) = await WingetService.UpgradeAsync(row.Id, interactive, asAdministrator);

                TweakEngine.LogChange(
                    "app." + row.Id,
                    "update " + row.Upgrade.Current + " -> " + row.Upgrade.Available,
                    ok ? "succeeded" : "failed: " + message);

                if (ok)
                {
                    _all.RemoveAll(u => string.Equals(u.Id, row.Id, StringComparison.OrdinalIgnoreCase));
                    updated.Add(row);
                    row.Status = "Updated to " + row.Upgrade.Available;
                }
                else
                {
                    // The tile only holds the result; the full reason goes in the list below.
                    failed.Add(new UpgradeFailure(row.Name, message));
                    if (asAdministrator)
                    {
                        row.Status = "Failed (reason below)";
                        row.IsSelected = false;
                    }
                    else
                    {
                        // Stays ticked: one click on "Update as administrator" tries again.
                        row.Status = "Failed: run as administrator";
                    }
                }
            }
        }
        finally
        {
            _page.Working = false;
            SetBusy(false);
        }

        // Updated apps leave the list; failed ones stay with the reason.
        foreach (UpgradeRowViewModel row in updated)
        {
            Upgrades.Remove(row);
        }

        UpdateSummary();
        Failures = failed;

        if (failed.Count == 0)
        {
            _page.ShowMessage("Update completed", updated.Count + " apps updated.", InfoBarSeverity.Success);
        }
        else
        {
            _page.ShowMessage(
                "Update completed with errors",
                "Failed for: " + string.Join(", ", failed.Select(f => f.Name)) + ". The reason is written below the list of updates.",
                InfoBarSeverity.Warning);
        }
    }

    // ---------- Background notifications ----------

    public IReadOnlyList<NumberChoice> Intervals { get; } = new[]
    {
        new NumberChoice("3 hours", 3),
        new NumberChoice("6 hours", 6),
        new NumberChoice("12 hours", 12),
        new NumberChoice("24 hours", 24),
    };

    public string BackgroundStatus { get => _backgroundStatus; private set { _backgroundStatus = value; Raise(); } }

    /// <summary>Background check with a notification: switching it saves the scheduled task at once.</summary>
    public bool NotifyEnabled
    {
        get => _notify;
        set
        {
            if (value == _notify)
            {
                return;
            }

            _notify = value;
            Raise();

            if (!_loadingBackground)
            {
                _ = ApplyNotifyAsync(value);
            }
        }
    }

    public int IntervalHours
    {
        get => _intervalHours;
        set
        {
            if (value == _intervalHours || value <= 0)
            {
                return;
            }

            _intervalHours = value;
            Raise();

            if (!_loadingBackground && _notify)
            {
                _ = ApplyIntervalAsync(value);
            }
        }
    }

    public async Task LoadBackgroundStateAsync()
    {
        _loadingBackground = true;

        try
        {
            (bool check, int hours) = await Task.Run(() => (
                BackgroundUpdates.IsCheckEnabled,
                BackgroundUpdates.LoadSettings().IntervalHours));

            NotifyEnabled = check;
            IntervalHours = Intervals.Any(i => i.Value == hours) ? hours : 6;
        }
        catch (Exception)
        {
            // State not readable: the controls stay off.
        }
        finally
        {
            _loadingBackground = false;
        }
    }

    private async Task ApplyNotifyAsync(bool enable)
    {
        int hours = _intervalHours;

        try
        {
            await Task.Run(() => BackgroundUpdates.SetCheck(enable, hours));
            BackgroundStatus = enable
                ? "WinTune checks for app updates when you sign in and then every " + hours + " hours, and tells you about new ones."
                : "Background update checks are off.";
        }
        catch (Exception ex)
        {
            // Back to the real state, without saving again.
            _notify = !enable;
            Raise(nameof(NotifyEnabled));
            _page.ShowMessage("Change failed", ex.Message, InfoBarSeverity.Error);
        }
    }

    private async Task ApplyIntervalAsync(int hours)
    {
        try
        {
            await Task.Run(() => BackgroundUpdates.SetCheck(true, hours));
            BackgroundStatus = "WinTune will check for app updates every " + hours + " hours.";
        }
        catch (Exception ex)
        {
            _page.ShowMessage("Change failed", ex.Message, InfoBarSeverity.Error);
        }
    }

    [RelayCommand]
    private async Task TestNotificationAsync()
    {
        bool shown = await BackgroundUpdates.SendTestAsync();

        if (shown)
        {
            _page.ShowMessage(
                "Notification sent",
                "If you do not see it, check that notifications are on for WinTune in Windows settings (System, Notifications) and that Do not disturb is off.",
                InfoBarSeverity.Success);
        }
        else
        {
            _page.ShowMessage("Notification failed", "Windows did not show the notification.", InfoBarSeverity.Error);
        }
    }
}
