using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace WinTune.Core;

/// <summary>
/// Chooses the software profile of the mouse: the first profile with one of its apps running, otherwise the
/// default one. It applies the buttons (through <see cref="MouseButtonService"/>) and the DPI and report rate.
/// Everything stays in WinTune: the profile saved inside the mouse is never written here.
/// </summary>
public static class MouseProfileService
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly object TimerGate = new();
    private static Timer? _timer;
    private static string? _appliedKey;
    private static bool _deviceApplied = true;
    private static DateTime _lastDeviceTry = DateTime.MinValue;
    private static DateTime _lastScan = DateTime.MinValue;
    private static DateTime _lastModeCheck = DateTime.MinValue;
    private static bool _rescan;

    /// <summary>Name of the software profile in use ("" when software mode is off).</summary>
    public static string ActiveProfile { get; private set; } = "";

    /// <summary>Why that profile is in use.</summary>
    public static string ActiveReason { get; private set; } = "";

    /// <summary>Raised (on a background thread) when the profile in use changes.</summary>
    public static event Action? ActiveChanged;

    public static MouseSaved GetSaved(string mouseName)
    {
        if (!AppSettings.Current.Mouse.TryGetValue(mouseName, out MouseSaved? saved))
        {
            saved = new MouseSaved();
            AppSettings.Current.Mouse[mouseName] = saved;
        }

        saved.EnsureProfiles();
        return saved;
    }

    /// <summary>"cs2", from "cs2.exe" or "C:\\Games\\cs2.exe".</summary>
    public static string NormalizeApp(string app) =>
        Path.GetFileNameWithoutExtension(app.Trim()).ToLowerInvariant();

    /// <summary>Programs with a window, to offer in the list of apps.</summary>
    public static List<string> RunningWindowApps()
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Process p in Process.GetProcesses())
        {
            try
            {
                if (p.MainWindowHandle != IntPtr.Zero && p.ProcessName.Length > 0)
                {
                    names.Add(p.ProcessName.ToLowerInvariant());
                }
            }
            catch
            {
                // Process ended or not readable.
            }
            finally
            {
                p.Dispose();
            }
        }

        names.Remove("wintune");
        return names.ToList();
    }

    /// <summary>Applies the right profile again now (after a change in the settings).</summary>
    public static async Task RefreshAsync()
    {
        EnsureTimer();
        await Gate.WaitAsync();
        try
        {
            _appliedKey = null;
            await EvaluateAsync();
        }
        finally
        {
            Gate.Release();
        }
    }

    private static void EnsureTimer()
    {
        lock (TimerGate)
        {
            _timer ??= new Timer(_ => Tick(), null, 2500, 2500);
        }
    }

    private static void Tick()
    {
        if (!Gate.Wait(0))
        {
            return;
        }

        try
        {
            EvaluateAsync().GetAwaiter().GetResult();
        }
        catch
        {
            // The check runs again on the next tick.
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>Raised (on any thread) when the mouse passes from WinTune to OpenMouse or back.</summary>
    public static event Action? OpenMouseChanged;

    /// <summary>
    /// Gives the mouse to OpenMouse (true) or back to WinTune (false).
    /// To OpenMouse: the software profile is released and the mouse goes back to the profile saved in it, which OpenMouse edits.
    /// Back to WinTune: the software profile (if any) is applied again.
    /// </summary>
    public static async Task SetOpenMouseAsync(bool on)
    {
        if (AppSettings.Current.UseOpenMouse == on)
        {
            return;
        }

        AppSettings.Current.UseOpenMouse = on;
        AppSettings.Current.Save();
        await RefreshAsync();

        if (on && LogitechService.Current is { HasProfiles: true, SoftwareMode: true } device)
        {
            await LogitechService.SetSoftwareModeAsync(device, false);
        }

        OpenMouseChanged?.Invoke();
    }

    private static async Task EvaluateAsync()
    {
        // With OpenMouse WinTune does not touch the mouse: same as no software profile.
        KeyValuePair<string, MouseSaved> entry = AppSettings.Current.UseOpenMouse
            ? default
            : AppSettings.Current.Mouse.FirstOrDefault(kv => kv.Value.Software);
        if (entry.Value is null)
        {
            if (_appliedKey != "")
            {
                _appliedKey = "";
                MouseButtonService.ApplyBindings(null);
                ActiveProfile = "";
                ActiveReason = "";
                ActiveChanged?.Invoke();
            }

            return;
        }

        List<SoftwareProfile> profiles = entry.Value.EnsureProfiles().ToList();
        SoftwareProfile chosen = profiles.First(p => p.IsDefault);
        string reason = "no app of the other profiles is running";

        if (profiles.Any(p => !p.IsDefault && p.Apps.Count > 0))
        {
            HashSet<string> running = RunningNames();
            foreach (SoftwareProfile p in profiles.Where(p => !p.IsDefault))
            {
                string? app = p.Apps.FirstOrDefault(a => running.Contains(NormalizeApp(a)));
                if (app is not null)
                {
                    chosen = p;
                    reason = app + " is running";
                    break;
                }
            }
        }

        string key = entry.Key + "|" + chosen.Name + "|" + chosen.Dpi + "|" + chosen.RateHz + "|" + string.Join(",", chosen.Buttons);
        bool changed = key != _appliedKey;
        bool retryDevice = !_deviceApplied && DateTime.UtcNow - _lastDeviceTry > TimeSpan.FromSeconds(30);
        if (!changed && !retryDevice)
        {
            await CheckModeAsync(chosen);
            return;
        }

        if (changed)
        {
            _appliedKey = key;
            ActiveProfile = chosen.Name;
            ActiveReason = reason;
            MouseButtonService.ApplyBindings(chosen.Buttons);
        }

        _lastDeviceTry = DateTime.UtcNow;
        _deviceApplied = await ApplyDeviceValuesAsync(chosen);

        if (changed)
        {
            ActiveChanged?.Invoke();
        }
    }

    /// <summary>
    /// Every 15 seconds: checks that the mouse is still in software mode. A mouse goes back to the profile saved in it
    /// when it is switched off or reconnected (also after a restart of the PC, or when the receiver is plugged in again):
    /// then software mode, DPI and report rate are applied again.
    /// </summary>
    private static async Task CheckModeAsync(SoftwareProfile profile)
    {
        if (!_deviceApplied || DateTime.UtcNow - _lastModeCheck < TimeSpan.FromSeconds(15))
        {
            return;
        }

        _lastModeCheck = DateTime.UtcNow;
        LogitechDevice? device = LogitechService.Current;
        bool? software = device is { HasProfiles: true } ? await LogitechService.ReadSoftwareModeAsync(device) : device is null ? null : true;
        if (software == true)
        {
            return;
        }

        // Back to its own profile, or no answer (the device may have a new address after a restart or sleep: search again).
        _rescan = software is null;
        _lastDeviceTry = DateTime.UtcNow;
        _deviceApplied = await ApplyDeviceValuesAsync(profile);
    }

    private static async Task<bool> ApplyDeviceValuesAsync(SoftwareProfile profile)
    {
        LogitechDevice? device = LogitechService.Current;
        if ((device is null || _rescan) && DateTime.UtcNow - _lastScan > TimeSpan.FromSeconds(30))
        {
            _lastScan = DateTime.UtcNow;
            _rescan = false;
            await LogitechService.ScanAsync();
            device = LogitechService.Current;
        }

        if (device is null)
        {
            return false;
        }

        // The mouse goes back to its own profile when switched off: software mode is turned on again.
        bool ok = true;
        if (device.HasProfiles)
        {
            ok = await LogitechService.SetSoftwareModeAsync(device, true) is null;
        }

        if (profile.Dpi is int dpi)
        {
            (_, string? error) = await LogitechService.SetDpiAsync(device, dpi);
            ok &= error is null;
        }

        if (profile.RateHz is int hz)
        {
            ok &= await LogitechService.SetReportRateAsync(device, hz) is null;
        }

        // Something did not answer: next time the device is searched again.
        _rescan = !ok;
        return ok;
    }

    private static HashSet<string> _runningCache = new(StringComparer.OrdinalIgnoreCase);
    private static DateTime _runningRead = DateTime.MinValue;

    /// <summary>Names of the running processes; read at most once a second (shared with the keyboard profiles).</summary>
    internal static HashSet<string> RunningNames()
    {
        lock (TimerGate)
        {
            if (DateTime.UtcNow - _runningRead < TimeSpan.FromSeconds(1))
            {
                return _runningCache;
            }
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Process p in Process.GetProcesses())
        {
            try
            {
                names.Add(p.ProcessName.ToLowerInvariant());
            }
            catch
            {
                // Process ended.
            }
            finally
            {
                p.Dispose();
            }
        }

        lock (TimerGate)
        {
            _runningCache = names;
            _runningRead = DateTime.UtcNow;
        }

        return names;
    }
}
