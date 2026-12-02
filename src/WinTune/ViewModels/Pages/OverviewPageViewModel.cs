using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.Input;
using WinTune.Core;
using WinTune.Views;
using WinTune.Views.Pages;
using Wpf.Ui.Controls;

namespace WinTune.ViewModels;

/// <summary>Row of the "Changed settings" list.</summary>
public sealed record DifferenceRow(string Title, string Detail);

/// <summary>Home: profile state, quick actions, checks, storage, reminders and OC notes.</summary>
public sealed partial class OverviewPageViewModel : ObservableObject
{
    // Reminders proposed the first time; after that the list belongs to the user.
    private static readonly string[] DefaultReminders =
    {
        "Enable XMP/EXPO in the BIOS",
        "Set the fan curve",
        "Enable Resizable BAR",
        "Check PBO and Curve Optimizer",
    };

    private const string TempCleanTag = "cleanTemp";

    // True while a display refresh rate change is waiting for confirmation.
    private bool _changingFrequency;

    private bool _checksLoaded;
    private bool _checksRunning;
    private bool _loadingReminders;

    private string _hardware = "";
    private string _profileTitle = "";
    private string _profileMessage = "";
    private InfoBarSeverity _profileSeverity = InfoBarSeverity.Informational;
    private bool _canReapply;
    private List<DifferenceRow>? _differences;
    private string _newReminder = "";
    private string _ocNotes = "";
    private bool _notesEdited;
    private string _notesStatus = "";

    public ObservableCollection<CheckTileViewModel> Checks { get; } = new();

    public ObservableCollection<DriveTileViewModel> Drives { get; } = new();

    public ObservableCollection<ReminderRowViewModel> Reminders { get; } = new();

    /// <summary>The quick actions "clean" and "shutdown" point to the utilities at the bottom of the page.</summary>
    public event Action? ShowUtilitiesRequested;

    public async Task LoadAsync()
    {
        RefreshProfileState();
        LoadRemindersAndNotes();

        if (!_checksLoaded || _stale)
        {
            _checksLoaded = true;
            _stale = false;
            await RunChecksAsync();
        }
    }

    // The window came back from the notification area while another page was open: checks again when Home is opened.
    private bool _stale;

    /// <summary>The window came back from the notification area: checks again if visible, otherwise the next time Home opens.</summary>
    public async Task OnWindowReshownAsync(bool visible)
    {
        if (!visible)
        {
            _stale = true;
            return;
        }

        RefreshProfileState();
        await RunChecksAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        RefreshProfileState();
        await RunChecksAsync();
    }

    private static void Navigate(Type page)
    {
        if (Application.Current.MainWindow is MainWindow main)
        {
            main.NavigateTo(page);
        }
    }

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

    // ---------- Profile ----------

    public string Hardware { get => _hardware; private set { _hardware = value; Raise(); } }

    public string ProfileTitle { get => _profileTitle; private set { _profileTitle = value; Raise(); } }

    public string ProfileMessage { get => _profileMessage; private set { _profileMessage = value; Raise(); } }

    public InfoBarSeverity ProfileSeverity { get => _profileSeverity; private set { _profileSeverity = value; Raise(); } }

    public bool CanReapply { get => _canReapply; private set { _canReapply = value; Raise(); } }

    public List<DifferenceRow>? Differences
    {
        get => _differences;
        private set
        {
            _differences = value;
            Raise();
            Raise(nameof(DifferencesVisibility));
        }
    }

    public Visibility DifferencesVisibility => _differences is { Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;

    [RelayCommand]
    private async Task SaveProfileAsync()
    {
        Profile? existing = TryLoadProfile();

        try
        {
            if (existing != null && existing.Tweaks.Count > 0)
            {
                bool confirmed = await Dialogs.ConfirmAsync(
                    "Replace the profile?",
                    "The saved profile will be replaced with the current state of all optimizations.",
                    "Replace");

                if (!confirmed)
                {
                    return;
                }
            }

            ProfileService.Save(ProfileService.Capture(existing));
        }
        catch (Exception ex)
        {
            await Dialogs.InfoAsync("Saving failed", ex.Message);
        }

        RefreshProfileState();
    }

    [RelayCommand]
    private async Task ReapplyAsync()
    {
        try
        {
            Profile? profile = ProfileService.Load();
            if (profile is null || profile.Tweaks.Count == 0)
            {
                return;
            }

            List<ProfileDifference> differences = ProfileService.Compare(profile);
            if (differences.Count == 0)
            {
                RefreshProfileState();
                return;
            }

            bool confirmed = await Dialogs.ConfirmAsync(
                "Reapply the profile?",
                differences.Count + " settings will go back to the values of the profile \"" + profile.Name + "\".",
                "Reapply");

            if (!confirmed)
            {
                return;
            }

            List<string> errors = ProfileService.Apply(profile);
            if (errors.Count > 0)
            {
                await Dialogs.InfoAsync("Some changes failed", string.Join("\n", errors));
            }
        }
        catch (Exception ex)
        {
            await Dialogs.InfoAsync("Operation failed", ex.Message);
        }

        RefreshProfileState();
    }

    private void RefreshProfileState()
    {
        Hardware = SystemInfo.Summary;

        Profile? profile;
        try
        {
            profile = ProfileService.Load();
        }
        catch (Exception ex)
        {
            ShowProfileState("The saved profile cannot be read", ex.Message, InfoBarSeverity.Error, false, null);
            return;
        }

        if (profile is null || profile.Tweaks.Count == 0)
        {
            ShowProfileState(
                "No saved profile",
                "Set the optimizations as you like, then save the current state as a profile: from then on you will see here whether anything changes.",
                InfoBarSeverity.Informational,
                false,
                null);
            return;
        }

        List<ProfileDifference> differences = ProfileService.Compare(profile);
        if (differences.Count == 0)
        {
            ShowProfileState(
                "Everything matches the profile \"" + profile.Name + "\"",
                profile.Tweaks.Count + " settings checked.",
                InfoBarSeverity.Success,
                false,
                null);
            return;
        }

        List<DifferenceRow> rows = differences
            .Select(d => new DifferenceRow(
                d.Tweak.Category + " - " + d.Tweak.Title,
                "Profile: " + d.Tweak.DisplayValue(d.Expected) + "   ·   Now: " + d.Tweak.DisplayValue(d.Actual)))
            .ToList();

        ShowProfileState(
            differences.Count == 1
                ? "1 setting has changed from the profile"
                : differences.Count + " settings have changed from the profile",
            "You can restore them to the profile values or save the current state as a new profile.",
            InfoBarSeverity.Warning,
            true,
            rows);
    }

    private void ShowProfileState(string title, string message, InfoBarSeverity severity, bool canReapply, List<DifferenceRow>? rows)
    {
        ProfileTitle = title;
        ProfileMessage = message;
        ProfileSeverity = severity;
        CanReapply = canReapply;
        Differences = rows;
    }

    // ---------- Quick actions ----------

    [RelayCommand]
    private void QuickAction(string? action)
    {
        switch (action)
        {
            case "restore":
                Navigate(typeof(HistoryPage));
                break;
            case "apps":
                Navigate(typeof(AppPage));
                break;
            default:
                // Cleanup and shutdown are at the bottom of this page.
                ShowUtilitiesRequested?.Invoke();
                break;
        }
    }

    // ---------- Checks ----------

    public bool ChecksIdle => !_checksRunning;

    public Visibility ChecksBusyVisibility => _checksRunning ? Visibility.Visible : Visibility.Collapsed;

    private void SetChecksRunning(bool running)
    {
        _checksRunning = running;
        Raise(nameof(ChecksIdle));
        Raise(nameof(ChecksBusyVisibility));
    }

    /// <summary>
    /// Runs all the checks. The first time the tiles appear one group at a time; when tiles are already shown
    /// (coming back from the notification area, Refresh) they stay on screen and are replaced only when the new results are ready.
    /// </summary>
    private async Task RunChecksAsync()
    {
        if (_checksRunning)
        {
            return;
        }

        SetChecksRunning(true);

        // Tiles already on screen: keep them until the new ones are ready.
        bool quiet = Checks.Count > 0;
        CheckTileViewModel? previousUpdates = Checks.LastOrDefault(t => t.Title == UpdatesTitle);

        try
        {
            LoadDrives();

            // The displays are read right away; the other checks take a few seconds.
            List<CheckTileViewModel> displayTiles = BuildDisplayTiles();

            if (!quiet)
            {
                ShowTiles(displayTiles);
            }

            List<CheckResult> results = await SystemChecks.RunAsync();

            var fresh = new List<CheckTileViewModel>();
            for (int i = 0; i < results.Count; i++)
            {
                fresh.Add(new CheckTileViewModel(results[i]));

                // The displays come right after the RAM, which is the first check.
                if (i == 0)
                {
                    fresh.AddRange(displayTiles);
                }
            }

            if (!quiet)
            {
                ShowTiles(fresh);
            }

            CheckTileViewModel sensors = await BuildSensorsTileAsync();
            fresh.Add(sensors);
            if (!quiet)
            {
                Checks.Add(sensors);
            }

            CheckTileViewModel temp = await BuildTempTileAsync();
            fresh.Add(temp);
            if (!quiet)
            {
                Checks.Add(temp);
            }

            // The app updates check needs winget and a few seconds: until it answers, the previous result
            // (or "Checking...") is shown.
            CheckTileViewModel updatesTile = previousUpdates ?? new CheckTileViewModel(
                new CheckResult(UpdatesTitle, CheckLevel.Info, "Checking...", "Looking for app updates with winget."),
                "", null, typeof(AppPage));
            fresh.Add(updatesTile);

            if (quiet)
            {
                ShowTiles(fresh);
            }
            else
            {
                Checks.Add(updatesTile);
            }

            CheckTileViewModel finalTile = await BuildUpdatesTileAsync();
            int updatesIndex = Checks.IndexOf(updatesTile);
            if (updatesIndex >= 0)
            {
                Checks[updatesIndex] = finalTile;
            }
        }
        catch (Exception ex)
        {
            Checks.Add(new CheckTileViewModel(new CheckResult("Checks", CheckLevel.Warning, "Failed", ex.Message)));
        }
        finally
        {
            SetChecksRunning(false);
        }
    }

    private const string UpdatesTitle = "App updates";

    private void ShowTiles(List<CheckTileViewModel> tiles)
    {
        Checks.Clear();
        foreach (CheckTileViewModel tile in tiles)
        {
            Checks.Add(tile);
        }
    }

    private void LoadDrives()
    {
        // Read first and shown all together, so the drives do not disappear for a moment.
        var drives = new List<DriveTileViewModel>();

        try
        {
            foreach (DriveInfo d in DriveInfo.GetDrives())
            {
                if (d.DriveType != DriveType.Fixed || !d.IsReady || d.TotalSize <= 0)
                {
                    continue;
                }

                string label = string.Empty;
                try
                {
                    label = d.VolumeLabel;
                }
                catch (Exception)
                {
                    // Label not readable: the generic name is used.
                }

                drives.Add(new DriveTileViewModel("(" + d.Name.TrimEnd('\\') + ")", label, d.AvailableFreeSpace, d.TotalSize));
            }
        }
        catch (Exception)
        {
            // No readable drive: the section stays empty.
        }

        Drives.Clear();
        foreach (DriveTileViewModel drive in drives)
        {
            Drives.Add(drive);
        }
    }

    /// <summary>A click on a drive opens Tools, where SpaceSniffer shows what takes up the space.</summary>
    [RelayCommand]
    private void OpenStorage() => Navigate(typeof(ToolPage));

    [RelayCommand]
    private void OpenTile(CheckTileViewModel? tile)
    {
        if (tile?.NavigateTo is Type page)
        {
            Navigate(page);
        }
    }

    /// <summary>Tile of the temporary files: warns when they take more than the limit of the settings.</summary>
    private static async Task<CheckTileViewModel> BuildTempTileAsync()
    {
        const string title = "Temporary files";

        try
        {
            long total = await CleanupService.MeasureAsync(CleanupService.UserTemp)
                + await CleanupService.MeasureAsync(CleanupService.WindowsTemp)
                + await CleanupService.MeasureAsync(CleanupService.UpdateCache)
                + await CleanupService.MeasureAsync(CleanupService.RecycleBin);

            // The limit is a percentage of the system drive, so it fits small and large disks alike.
            double percent = Math.Clamp(AppSettings.Current.TempWarningPercent, 0.5, 100);
            string drive = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? "C:\\";
            long driveSize = new DriveInfo(drive).TotalSize;
            long limit = (long)(driveSize * percent / 100.0);
            string size = CleanupService.FormatSize(total);
            string limitText = percent.ToString("0.#") + "% of " + drive.TrimEnd('\\') + " (" + CleanupService.FormatSize(limit) + ")";

            if (total >= limit)
            {
                return new CheckTileViewModel(
                    new CheckResult(title, CheckLevel.Warning, size, "Over " + limitText + " in the Temp folders, Windows Update cache and Recycle Bin. Files in use are skipped."),
                    "Clean now",
                    TempCleanTag,
                    typeof(UtilitiesPage));
            }

            return new CheckTileViewModel(
                new CheckResult(title, CheckLevel.Ok, size, "Under the limit of " + limitText + " (Temp folders, Windows Update cache and Recycle Bin). Click to open the cleanup."),
                "",
                null,
                typeof(UtilitiesPage));
        }
        catch (Exception ex)
        {
            return new CheckTileViewModel(new CheckResult(title, CheckLevel.Info, "Not available", ex.Message));
        }
    }

    private async Task CleanTempAsync(CheckTileViewModel tile)
    {
        try
        {
            // The Recycle Bin is counted but not emptied here: its files cannot be recovered (Disk cleanup below does it).
            long freed = await CleanupService.CleanAsync(CleanupService.UserTemp);
            freed += await CleanupService.CleanAsync(CleanupService.WindowsTemp);
            freed += await CleanupService.CleanAsync(CleanupService.UpdateCache);
            TweakEngine.LogChange("cleanup.disk", "temporary files", CleanupService.FormatSize(freed) + " freed");
        }
        catch
        {
            // The tile is measured again below and shows what is left.
        }

        int index = Checks.IndexOf(tile);
        CheckTileViewModel fresh = await BuildTempTileAsync();
        if (index >= 0 && index < Checks.Count)
        {
            Checks[index] = fresh;
        }
    }

    private static async Task<CheckTileViewModel> BuildSensorsTileAsync()
    {
        const string title = "Temperatures";

        try
        {
            List<HardwareReading> data = await Task.Run(SensorService.Read);
            float? cpu = SensorService.FindCpuTemperature(data);
            float? gpu = SensorService.FindGpuTemperature(data);

            if (cpu is null && gpu is null)
            {
                return new CheckTileViewModel(
                    new CheckResult(title, CheckLevel.Info, "Not available", "CPU sensors may need the PawnIO driver. Click to open Sensors."),
                    "", null, typeof(SensorsPage));
            }

            var parts = new List<string>();
            if (cpu is float c)
            {
                parts.Add("CPU " + Math.Round(c).ToString("0") + " °C");
            }

            if (gpu is float g)
            {
                parts.Add("GPU " + Math.Round(g).ToString("0") + " °C");
            }

            bool hot = (cpu ?? 0) >= 85 || (gpu ?? 0) >= 85;

            return new CheckTileViewModel(
                new CheckResult(
                    title,
                    hot ? CheckLevel.Warning : CheckLevel.Ok,
                    string.Join("  ·  ", parts),
                    hot ? "Running hot. Click to open Sensors." : "Click to open Sensors."),
                "", null, typeof(SensorsPage));
        }
        catch (Exception ex)
        {
            return new CheckTileViewModel(new CheckResult(title, CheckLevel.Info, "Could not read", ex.Message));
        }
    }

    private static async Task<CheckTileViewModel> BuildUpdatesTileAsync()
    {
        const string title = UpdatesTitle;

        try
        {
            string? version = await WingetService.GetVersionAsync();
            if (version is null)
            {
                return new CheckTileViewModel(
                    new CheckResult(title, CheckLevel.Info, "winget not available", "Click to open the Apps page."),
                    "", null, typeof(AppPage));
            }

            List<WingetUpgrade> all = await WingetService.GetUpgradesAsync();
            Dictionary<string, string> ignored = TryLoadProfile()?.IgnoredUpdates
                ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            List<WingetUpgrade> pending = all.Where(u => !ignored.ContainsKey(u.Id)).ToList();

            if (pending.Count == 0)
            {
                return new CheckTileViewModel(
                    new CheckResult(title, CheckLevel.Ok, "All apps are up to date", "Click to open the Apps page."),
                    "", null, typeof(AppPage));
            }

            string names = string.Join(", ", pending.Take(3).Select(u => u.Name))
                + (pending.Count > 3 ? " and " + (pending.Count - 3) + " more" : "");
            return new CheckTileViewModel(
                new CheckResult(
                    title,
                    CheckLevel.Warning,
                    pending.Count == 1 ? "1 update available" : pending.Count + " updates available",
                    names + "  ·  Click to open the Apps page."),
                "", null, typeof(AppPage));
        }
        catch (Exception ex)
        {
            return new CheckTileViewModel(
                new CheckResult(title, CheckLevel.Info, "Could not check", ex.Message),
                "", null, typeof(AppPage));
        }
    }

    private static List<CheckTileViewModel> BuildDisplayTiles()
    {
        var tiles = new List<CheckTileViewModel>();

        try
        {
            List<DisplayInfo> displays = DisplayService.List();

            foreach (DisplayInfo display in displays)
            {
                string title = displays.Count == 1 ? "Display refresh rate" : "Display refresh rate " + display.Number;
                string resolution = display.Width + " x " + display.Height;

                if (display.IsAtMax)
                {
                    tiles.Add(new CheckTileViewModel(new CheckResult(
                        title,
                        CheckLevel.Ok,
                        display.CurrentHz + " Hz",
                        resolution + "  ·  This is the maximum refresh rate at this resolution.")));
                }
                else
                {
                    tiles.Add(new CheckTileViewModel(
                        new CheckResult(
                            title,
                            CheckLevel.Warning,
                            display.CurrentHz + " Hz out of " + display.MaxHz + " Hz",
                            resolution + "  ·  The display supports a higher refresh rate."),
                        "Set " + display.MaxHz + " Hz",
                        display));
                }
            }
        }
        catch
        {
            // Without the displays reading the tile simply does not appear.
        }

        return tiles;
    }

    /// <summary>The button of a tile: clean the temporary files, or set the maximum refresh rate of a display.</summary>
    [RelayCommand]
    private async Task TileActionAsync(CheckTileViewModel? tile)
    {
        if (tile is null)
        {
            return;
        }

        if (tile.Tag as string == TempCleanTag)
        {
            await CleanTempAsync(tile);
            return;
        }

        if (tile.Tag is not DisplayInfo display || _changingFrequency)
        {
            return;
        }

        _changingFrequency = true;
        try
        {
            try
            {
                DisplayService.SetFrequency(display.DeviceName, display.MaxHz);
            }
            catch (Exception ex)
            {
                ShowProfileState("Refresh rate not set", ex.Message, InfoBarSeverity.Error, _canReapply, _differences);
                return;
            }

            // As Windows does: if nobody confirms (for example because the screen stayed black)
            // after a few seconds the previous refresh rate comes back.
            bool keep = await Dialogs.ConfirmCountdownAsync(
                "Keep " + display.MaxHz + " Hz?",
                seconds => "The display refresh rate is now " + display.MaxHz + " Hz. If the picture looks fine, press \"Keep\".\n\n"
                    + "Without confirmation, in " + seconds + " seconds it goes back to " + display.CurrentHz + " Hz.",
                "Keep " + display.MaxHz + " Hz",
                "Go back to " + display.CurrentHz + " Hz",
                20);

            if (!keep)
            {
                try
                {
                    DisplayService.SetFrequency(display.DeviceName, display.CurrentHz);
                }
                catch
                {
                    // If the restore fails the new rate stays: the tile will show the real state.
                }
            }
        }
        finally
        {
            _changingFrequency = false;
        }

        await RunChecksAsync();
    }

    // ---------- Reminders and OC notes ----------

    public string NewReminder { get => _newReminder; set { _newReminder = value ?? ""; Raise(); } }

    /// <summary>BIOS values and other notes, kept in the profile.</summary>
    public string OcNotes
    {
        get => _ocNotes;
        set
        {
            _ocNotes = value ?? "";
            _notesEdited = true;
            Raise();
        }
    }

    public string NotesStatus { get => _notesStatus; private set { _notesStatus = value; Raise(); } }

    private void LoadRemindersAndNotes()
    {
        _loadingReminders = true;
        try
        {
            foreach (ReminderRowViewModel row in Reminders)
            {
                row.PropertyChanged -= OnReminderChanged;
            }

            Reminders.Clear();

            Profile? profile = TryLoadProfile();

            if (profile is null || !profile.HasReminders)
            {
                foreach (string text in DefaultReminders)
                {
                    AddReminderRow(text, false);
                }
            }
            else
            {
                foreach (ProfileReminder reminder in profile.Reminders)
                {
                    AddReminderRow(reminder.Text, reminder.Done);
                }
            }

            // Unsaved notes must not be overwritten when coming back to the page.
            if (!_notesEdited)
            {
                _ocNotes = profile?.OcNotes ?? "";
                Raise(nameof(OcNotes));
                NotesStatus = "";
            }
        }
        finally
        {
            _loadingReminders = false;
        }
    }

    private void AddReminderRow(string text, bool done)
    {
        var row = new ReminderRowViewModel(text, done);
        row.PropertyChanged += OnReminderChanged;
        Reminders.Add(row);
    }

    private void OnReminderChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_loadingReminders)
        {
            SaveReminders();
        }
    }

    private void SaveReminders()
    {
        try
        {
            Profile profile = TryLoadProfile() ?? new Profile();
            profile.Reminders.Clear();
            profile.Reminders.AddRange(Reminders.Select(r => new ProfileReminder(r.Text, r.IsDone)));
            profile.HasReminders = true;
            ProfileService.Save(profile);
        }
        catch (Exception ex)
        {
            NotesStatus = "Saving failed: " + ex.Message;
        }
    }

    [RelayCommand]
    private void AddReminder()
    {
        string text = _newReminder.Trim();
        if (text.Length == 0)
        {
            return;
        }

        AddReminderRow(text, false);
        NewReminder = "";
        SaveReminders();
    }

    [RelayCommand]
    private void RemoveDoneReminders()
    {
        List<ReminderRowViewModel> done = Reminders.Where(r => r.IsDone).ToList();
        if (done.Count == 0)
        {
            return;
        }

        foreach (ReminderRowViewModel row in done)
        {
            row.PropertyChanged -= OnReminderChanged;
            Reminders.Remove(row);
        }

        SaveReminders();
    }

    [RelayCommand]
    private void SaveNotes()
    {
        try
        {
            Profile profile = TryLoadProfile() ?? new Profile();
            profile.OcNotes = _ocNotes.Trim();
            ProfileService.Save(profile);
            _notesEdited = false;
            NotesStatus = "Saved at " + DateTime.Now.ToString("HH:mm");
        }
        catch (Exception ex)
        {
            NotesStatus = "Saving failed: " + ex.Message;
        }
    }
}
