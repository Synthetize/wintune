using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WinTune.Core;

/// <summary>Devices part of an exported profile: macros, mouse and keyboard settings.</summary>
public sealed class DevicesData
{
    public List<MouseMacro> Macros { get; set; } = new();

    /// <summary>Software profiles of each mouse model (DPI, report rate, buttons, apps).</summary>
    public Dictionary<string, MouseSaved> Mouse { get; set; } = new();

    public KeyboardSaved KeyRemap { get; set; } = new();

    public bool AccentsEnabled { get; set; }

    public string AccentsTrigger { get; set; } = KeyboardService.RightAlt;

    public List<KeyMapping> AccentsTable { get; set; } = new();

    /// <summary>The mouse is set with OpenMouse instead of WinTune.</summary>
    public bool UseOpenMouse { get; set; }
}

/// <summary>WinTune's own settings in an exported profile.</summary>
public sealed class PreferencesData
{
    public string Theme { get; set; } = "System";

    public bool HideOnClose { get; set; } = true;

    public bool StartWithWindows { get; set; }

    public bool CheckSelfUpdates { get; set; }

    public double TempWarningPercent { get; set; } = 5;

    public bool UpdateNotifications { get; set; }

    public int UpdateIntervalHours { get; set; } = 6;
}

/// <summary>
/// Copies the device settings and WinTune's own settings into an exported profile, and back.
/// They travel in the same file as the optimizations, in their own sections, because the mouse buttons
/// and the keyboard keys point to the macros by id: kept together, they always match.
/// On this PC they live in settings.json, not in profile.json.
/// </summary>
public static class SettingsTransfer
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>Raised after the device settings were replaced by an import: the Mouse page reads them again.</summary>
    public static event Action? DevicesImported;

    // ---------- Export ----------

    public static JsonObject CaptureDevices()
    {
        AppSettings s = AppSettings.Current;
        var data = new DevicesData
        {
            Macros = s.Macros,
            Mouse = s.Mouse,
            KeyRemap = s.KeyRemap,
            AccentsEnabled = s.KeyboardEnabled,
            AccentsTrigger = s.KeyboardTrigger,
            AccentsTable = s.KeyboardMappings,
            UseOpenMouse = s.UseOpenMouse,
        };

        return (JsonObject)JsonSerializer.SerializeToNode(data, Options)!;
    }

    public static JsonObject CapturePreferences()
    {
        AppSettings s = AppSettings.Current;
        var data = new PreferencesData
        {
            Theme = s.Theme,
            HideOnClose = s.HideOnClose,
            CheckSelfUpdates = s.CheckSelfUpdates,
            TempWarningPercent = s.TempWarningPercent,
        };

        // Scheduled tasks: if they cannot be read the defaults are exported.
        try
        {
            data.StartWithWindows = BackgroundUpdates.IsStartupEnabled;
            data.UpdateNotifications = BackgroundUpdates.IsCheckEnabled;
            data.UpdateIntervalHours = BackgroundUpdates.LoadSettings().IntervalHours;
        }
        catch
        {
            // Defaults stay.
        }

        return (JsonObject)JsonSerializer.SerializeToNode(data, Options)!;
    }

    // ---------- Reading an imported file ----------

    public static DevicesData? ReadDevices(JsonObject? node)
    {
        try
        {
            return node?.Deserialize<DevicesData>(Options);
        }
        catch
        {
            return null;
        }
    }

    public static PreferencesData? ReadPreferences(JsonObject? node)
    {
        try
        {
            return node?.Deserialize<PreferencesData>(Options);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Short summary for the import confirmation: "3 macros, mouse: 2 profiles, keyboard: 1 profile...".</summary>
    public static string Describe(DevicesData data)
    {
        var parts = new List<string>
        {
            data.Macros.Count == 1 ? "1 macro" : data.Macros.Count + " macros",
        };

        foreach (KeyValuePair<string, MouseSaved> mouse in data.Mouse)
        {
            int profiles = mouse.Value.Profiles.Count;
            parts.Add(mouse.Key + ": " + (profiles == 1 ? "1 software profile" : profiles + " software profiles"));
        }

        int keyProfiles = data.KeyRemap.Profiles.Count;
        int keys = data.KeyRemap.Profiles.Sum(p => p.Keys.Count);
        parts.Add("keyboard: " + keys + " remapped keys in " + Math.Max(1, keyProfiles) + (keyProfiles > 1 ? " profiles" : " profile"));
        parts.Add("accented letters " + (data.AccentsEnabled ? "on" : "off") + " (" + data.AccentsTable.Count + " keys)");
        if (data.UseOpenMouse)
        {
            parts.Add("mouse set with OpenMouse");
        }

        return string.Join(", ", parts);
    }

    public static string Describe(PreferencesData data) =>
        "theme " + data.Theme
        + ", start with Windows " + (data.StartWithWindows ? "on" : "off")
        + ", keep in the notification area " + (data.HideOnClose ? "on" : "off")
        + ", update notifications " + (data.UpdateNotifications ? "every " + data.UpdateIntervalHours + " hours" : "off");

    // ---------- Import ----------

    /// <summary>Replaces macros, mouse profiles, key remapping and accented letters with the imported ones, and applies them.</summary>
    public static void ApplyDevices(DevicesData data)
    {
        AppSettings s = AppSettings.Current;
        s.Macros = data.Macros ?? new List<MouseMacro>();
        s.Mouse = data.Mouse ?? new Dictionary<string, MouseSaved>();
        s.KeyRemap = data.KeyRemap ?? new KeyboardSaved();
        s.KeyRemap.EnsureProfiles();
        foreach (MouseSaved mouse in s.Mouse.Values)
        {
            mouse.EnsureProfiles();
        }

        s.KeyboardEnabled = data.AccentsEnabled;
        s.KeyboardTrigger = data.AccentsTrigger == KeyboardService.RightCtrl ? KeyboardService.RightCtrl : KeyboardService.RightAlt;
        if (data.AccentsTable is { Count: > 0 })
        {
            s.KeyboardMappings = data.AccentsTable;
        }

        s.Save();

        KeyboardService.Apply();
        KeyboardProfileService.Refresh();
        if (data.UseOpenMouse != s.UseOpenMouse)
        {
            // Applies the mouse profiles too, and shows the right mouse tab.
            _ = MouseProfileService.SetOpenMouseAsync(data.UseOpenMouse);
        }
        else
        {
            MouseButtonService.ApplyFromSettings();
        }

        DevicesImported?.Invoke();
    }

    /// <summary>Applies WinTune's own settings. Returns what could not be applied.</summary>
    public static List<string> ApplyPreferences(PreferencesData data)
    {
        var errors = new List<string>();
        AppSettings s = AppSettings.Current;

        s.Theme = data.Theme is "Light" or "Dark" ? data.Theme : "System";
        s.HideOnClose = data.HideOnClose;
        s.CheckSelfUpdates = data.CheckSelfUpdates;
        s.TempWarningPercent = Math.Clamp(data.TempWarningPercent, 0.5, 100);
        s.Save();

        try
        {
            if (data.HideOnClose)
            {
                TrayService.Enable();
            }
            else
            {
                TrayService.Disable();
            }
        }
        catch (Exception ex)
        {
            errors.Add("Notification area: " + ex.Message);
        }

        try
        {
            BackgroundUpdates.SetStartup(data.StartWithWindows);
        }
        catch (Exception ex)
        {
            errors.Add("Start with Windows: " + ex.Message);
        }

        try
        {
            int hours = data.UpdateIntervalHours is 3 or 6 or 12 or 24 ? data.UpdateIntervalHours : 6;
            BackgroundUpdates.SetCheck(data.UpdateNotifications, hours);
        }
        catch (Exception ex)
        {
            errors.Add("Update notifications: " + ex.Message);
        }

        return errors;
    }
}
