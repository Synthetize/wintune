using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WinTune.Core;
using WinTune.Views;
using Wpf.Ui.Controls;

namespace WinTune.ViewModels;

/// <summary>A line of the change log.</summary>
public sealed class ChangeRow
{
    public required string Title { get; init; }

    public required string Detail { get; init; }

    public required string When { get; init; }

    /// <summary>The optimization changed, when it is in the catalog and can be put back.</summary>
    public Tweak? Tweak { get; init; }

    public string? Before { get; init; }

    public Visibility RestoreVisibility => Tweak is not null && Before is not null ? Visibility.Visible : Visibility.Collapsed;
}

/// <summary>History and restore: change log with undo, restore points and profiles.</summary>
public sealed partial class HistoryPageViewModel : PageViewModel
{
    private const string ProfileFilter = "WinTune profile (*.json)|*.json|All files (*.*)|*.*";
    private const int MaxRows = 200;

    private bool _restoreRead;
    private List<ChangeRow> _changes = new();
    private string _restoreStatus = "Last point: reading...";
    private bool _creatingRestore;
    private string _profileStatus = "";

    public async Task LoadAsync()
    {
        LoadChanges();
        UpdateProfileStatus();
        if (!_restoreRead)
        {
            _restoreRead = true;
            await UpdateRestoreStatusAsync();
        }
    }

    // ---------- Change history ----------

    public List<ChangeRow> Changes
    {
        get => _changes;
        private set
        {
            _changes = value;
            Raise();
            Raise(nameof(EmptyVisibility));
        }
    }

    public Visibility EmptyVisibility => _changes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    [RelayCommand]
    private void Refresh() => LoadChanges();

    private void LoadChanges()
    {
        var rows = new List<ChangeRow>();
        try
        {
            if (File.Exists(TweakEngine.ChangeLogPath))
            {
                Dictionary<string, Tweak> tweaks = TweakCatalog.All.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
                foreach (string line in File.ReadLines(TweakEngine.ChangeLogPath).Reverse().Take(MaxRows))
                {
                    if (Parse(line, tweaks) is ChangeRow row)
                    {
                        rows.Add(row);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            ShowMessage("Could not read the history", ex.Message, InfoBarSeverity.Error);
        }

        Changes = rows;
    }

    /// <summary>"2026-12-01 10:30:00 [tab] id [tab] before -> after".</summary>
    private static ChangeRow? Parse(string line, Dictionary<string, Tweak> tweaks)
    {
        string[] parts = line.Split('\t');
        if (parts.Length < 3)
        {
            return null;
        }

        string when = DateTime.TryParseExact(parts[0], "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime date)
            ? date.ToString("dd MMM yyyy, HH:mm")
            : parts[0];

        string id = parts[1];
        string change = string.Join("\t", parts.Skip(2));
        int arrow = change.IndexOf(" -> ", StringComparison.Ordinal);
        string? before = arrow >= 0 ? change[..arrow] : null;
        string after = arrow >= 0 ? change[(arrow + 4)..] : change;

        if (tweaks.TryGetValue(id, out Tweak? tweak))
        {
            bool known = before is not null && before != "?";
            return new ChangeRow
            {
                Title = tweak.Title,
                Detail = tweak.Category + ":  " + (known ? tweak.DisplayValue(before) + "  →  " : "") + tweak.DisplayValue(after),
                When = when,
                Tweak = tweak,
                Before = known ? before : null,
            };
        }

        return new ChangeRow
        {
            Title = Pretty(id),
            Detail = (before is not null && before != "?" ? before + "  →  " : "") + after,
            When = when,
        };
    }

    /// <summary>"mouse.PRO X SUPERLIGHT" → "Mouse: PRO X SUPERLIGHT", "cleanup.disk" → "Cleanup: disk".</summary>
    private static string Pretty(string id)
    {
        int dot = id.IndexOf('.');
        if (dot <= 0)
        {
            return id;
        }

        string area = id[..dot];
        return char.ToUpperInvariant(area[0]) + area[1..] + ": " + id[(dot + 1)..];
    }

    [RelayCommand]
    private async Task RestoreChangeAsync(ChangeRow? row)
    {
        if (row is not { Tweak: Tweak tweak, Before: string before })
        {
            return;
        }

        bool confirmed = await Dialogs.ConfirmAsync(
            "Restore \"" + tweak.Title + "\"?",
            "It goes back to: " + tweak.DisplayValue(before) + ".",
            "Restore");
        if (!confirmed)
        {
            return;
        }

        try
        {
            await Task.Run(() => TweakEngine.Apply(tweak, before));
            ShowMessage("Restored", tweak.Title + ": " + tweak.DisplayValue(before)
                + (tweak.NeedsRestart ? ". Restart the PC to complete it." : "."), InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ShowMessage("Restore failed", ex.Message, InfoBarSeverity.Error);
        }

        LoadChanges();
    }

    [RelayCommand]
    private void OpenLog()
    {
        try
        {
            if (!File.Exists(TweakEngine.ChangeLogPath))
            {
                ShowMessage("No log yet", "WinTune has not changed anything yet.", InfoBarSeverity.Informational);
                return;
            }

            Process.Start(new ProcessStartInfo(TweakEngine.ChangeLogPath) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            ShowMessage("Could not open the log", ex.Message, InfoBarSeverity.Error);
        }
    }

    // ---------- Restore point ----------

    public string RestoreStatus { get => _restoreStatus; private set { _restoreStatus = value; Raise(); } }

    public bool RestoreIdle => !_creatingRestore;

    public Visibility RestoreBusyVisibility => _creatingRestore ? Visibility.Visible : Visibility.Collapsed;

    private void SetCreatingRestore(bool creating)
    {
        _creatingRestore = creating;
        Raise(nameof(RestoreIdle));
        Raise(nameof(RestoreBusyVisibility));
    }

    [RelayCommand]
    private async Task CreateRestorePointAsync()
    {
        SetCreatingRestore(true);
        RestoreStatus = "Creating the restore point...";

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
            SetCreatingRestore(false);
        }

        await UpdateRestoreStatusAsync();
    }

    [RelayCommand]
    private void OpenRestoreWizard()
    {
        try
        {
            RestorePointService.OpenRestoreWizard();
        }
        catch (Exception ex)
        {
            ShowMessage("Could not open System Restore", ex.Message, InfoBarSeverity.Error);
        }
    }

    private async Task UpdateRestoreStatusAsync()
    {
        string? last = await RestorePointService.GetLastAsync();
        RestoreStatus = last is null
            ? "No restore point found. Create one before changing services or preinstalled apps."
            : "Last point: " + last;
    }

    // ---------- Profile ----------

    public string ProfileStatus { get => _profileStatus; private set { _profileStatus = value; Raise(); } }

    [RelayCommand]
    private async Task SaveProfileAsync()
    {
        try
        {
            Profile? existing = TryLoadProfile();
            if (existing != null)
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
            ShowMessage("Profile saved", "", InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ShowMessage("Saving failed", ex.Message, InfoBarSeverity.Error);
        }

        UpdateProfileStatus();
    }

    [RelayCommand]
    private void ExportProfile()
    {
        try
        {
            // Without a saved profile the current state is exported.
            Profile? saved = TryLoadProfile();
            Profile profile = saved is { Tweaks.Count: > 0 } ? saved : ProfileService.Capture(saved);

            var dialog = new SaveFileDialog
            {
                Title = "Export profile",
                FileName = "profile.json",
                Filter = ProfileFilter,
            };

            if (dialog.ShowDialog() == true)
            {
                // The saved tool configurations, the device settings (macros, mouse, keyboard)
                // and WinTune's own settings travel inside the exported file, in their own sections.
                List<string> tools = ExternalToolService.AttachBackups(profile);
                profile.Devices = SettingsTransfer.CaptureDevices();
                profile.Preferences = SettingsTransfer.CapturePreferences();
                try
                {
                    ProfileService.Save(profile, dialog.FileName);
                }
                finally
                {
                    profile.ToolBackups.Clear();
                    profile.Devices = null;
                    profile.Preferences = null;
                }

                ShowMessage(
                    "Profile exported",
                    dialog.FileName
                        + "\nIncludes optimizations, apps, macros, mouse and keyboard settings and WinTune settings"
                        + (tools.Count > 0 ? ", and the configurations of: " + string.Join(", ", tools) + "." : "."),
                    InfoBarSeverity.Success);
            }
        }
        catch (Exception ex)
        {
            ShowMessage("Export failed", ex.Message, InfoBarSeverity.Error);
        }
    }

    [RelayCommand]
    private async Task ImportProfileAsync()
    {
        try
        {
            var dialog = new OpenFileDialog
            {
                Title = "Import profile",
                Filter = ProfileFilter,
            };

            if (dialog.ShowDialog() != true)
            {
                return;
            }

            Profile? profile = ProfileService.Load(dialog.FileName);
            if (profile is null)
            {
                return;
            }

            List<ProfileDifference> differences = ProfileService.Compare(profile);
            DevicesData? devices = SettingsTransfer.ReadDevices(profile.Devices);
            PreferencesData? preferences = SettingsTransfer.ReadPreferences(profile.Preferences);

            // The parts of the file to apply, each one with its own tick.
            var parts = new List<(string Text, bool Checked)>();
            if (differences.Count > 0)
            {
                string list = string.Join("\n", differences.Take(8).Select(d =>
                    "   " + d.Tweak.Title + ": " + d.Tweak.DisplayValue(d.Actual) + " → " + d.Tweak.DisplayValue(d.Expected)));
                if (differences.Count > 8)
                {
                    list += "\n   ... and " + (differences.Count - 8);
                }

                parts.Add(("Optimizations: " + differences.Count + " settings differ from this PC\n" + list, true));
            }

            if (devices is not null)
            {
                parts.Add(("Devices & macros (replaces the ones on this PC): " + SettingsTransfer.Describe(devices), true));
            }

            if (preferences is not null)
            {
                parts.Add(("WinTune settings: " + SettingsTransfer.Describe(preferences), true));
            }

            bool applyTweaks = false;
            bool applyDevices = false;
            bool applyPreferences = false;

            if (parts.Count > 0)
            {
                (bool confirmed, bool[] chosen) = await Dialogs.ConfirmWithOptionsAsync(
                    "Import the profile \"" + profile.Name + "\"?",
                    "Choose what to apply on this PC.",
                    "Apply",
                    parts.ToArray());

                if (!confirmed)
                {
                    return;
                }

                int index = 0;
                applyTweaks = differences.Count > 0 && chosen[index++];
                applyDevices = devices is not null && chosen[index++];
                applyPreferences = preferences is not null && chosen[index];
            }

            var errors = new List<string>();
            var done = new List<string>();

            if (applyTweaks)
            {
                errors.AddRange(ProfileService.Apply(profile));
                done.Add(differences.Count + " optimizations");
            }

            if (applyDevices && devices is not null)
            {
                try
                {
                    SettingsTransfer.ApplyDevices(devices);
                    MacroEditorViewModel.Shared.Reload();
                    done.Add("macros, mouse and keyboard settings");
                }
                catch (Exception ex)
                {
                    errors.Add("Devices & macros: " + ex.Message);
                }
            }

            if (applyPreferences && preferences is not null)
            {
                errors.AddRange(SettingsTransfer.ApplyPreferences(preferences));
                if (Application.Current.MainWindow is Window main)
                {
                    ThemeService.Apply(main);
                }

                done.Add("WinTune settings");
            }

            if (errors.Count > 0)
            {
                ShowMessage("Profile imported with errors", string.Join("\n", errors), InfoBarSeverity.Error);
            }
            else if (done.Count > 0)
            {
                ShowMessage("Profile imported and applied", "Applied: " + string.Join(", ", done) + ".", InfoBarSeverity.Success);
            }
            else
            {
                ShowMessage("Profile imported", parts.Count == 0 ? "This PC already matches the profile." : "Nothing was applied.", InfoBarSeverity.Success);
            }

            // The reference profile of this PC holds only optimizations and apps: devices and settings live in settings.json.
            profile.Devices = null;
            profile.Preferences = null;

            // The tool configurations go into the data folder: they are put back from the Tools tab.
            List<string> importedTools = ExternalToolService.ImportBackups(profile);

            // The imported profile becomes the reference one of this PC.
            ProfileService.Save(profile);

            if (importedTools.Count > 0)
            {
                AppendMessage("Configurations imported for: " + string.Join(", ", importedTools)
                    + ". To apply them, open Apps > Tools and press \"Restore\".");
            }
        }
        catch (Exception ex)
        {
            ShowMessage("Import failed", ex.Message, InfoBarSeverity.Error);
        }

        UpdateProfileStatus();
        LoadChanges();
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

    private void UpdateProfileStatus()
    {
        Profile? profile = TryLoadProfile();
        ProfileStatus = profile is null
            ? "No saved profile. Export it to reapply your settings after a reinstall or on another PC."
            : "\"" + profile.Name + "\": " + profile.Tweaks.Count + " settings, " + profile.Apps.Count + " apps in the list.";
    }
}
