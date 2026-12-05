using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace WinTune.Core;

/// <summary>
/// Chooses the keyboard profile: the first profile with one of its apps running, otherwise the default one,
/// and hands its remapped keys to <see cref="KeyboardService"/>. Separate from the mouse profiles.
/// </summary>
public static class KeyboardProfileService
{
    private static readonly object Gate = new();
    private static Timer? _timer;
    private static string? _appliedKey;

    /// <summary>Name of the keyboard profile in use ("" when remapping is off).</summary>
    public static string ActiveProfile { get; private set; } = "";

    /// <summary>Why that profile is in use.</summary>
    public static string ActiveReason { get; private set; } = "";

    /// <summary>Raised (possibly on a background thread) when the profile in use changes.</summary>
    public static event Action? ActiveChanged;

    public static KeyboardSaved Saved
    {
        get
        {
            AppSettings.Current.KeyRemap ??= new KeyboardSaved();
            AppSettings.Current.KeyRemap.EnsureProfiles();
            return AppSettings.Current.KeyRemap;
        }
    }

    /// <summary>Applies the right profile again now (after a change in the settings).</summary>
    public static void Refresh()
    {
        lock (Gate)
        {
            _appliedKey = null;
            Evaluate();
            UpdateTimer();
        }
    }

    // The timer runs only when some profile has apps that can turn it on.
    private static void UpdateTimer()
    {
        KeyboardSaved saved = Saved;
        bool needed = saved.Enabled && saved.Profiles.Any(p => !p.IsDefault && p.Apps.Count > 0);
        if (needed && _timer is null)
        {
            _timer = new Timer(_ => Tick(), null, 2500, 2500);
        }
        else if (!needed && _timer is not null)
        {
            _timer.Dispose();
            _timer = null;
        }
    }

    private static void Tick()
    {
        if (!Monitor.TryEnter(Gate))
        {
            return;
        }

        try
        {
            Evaluate();
        }
        catch
        {
            // The check runs again on the next tick.
        }
        finally
        {
            Monitor.Exit(Gate);
        }
    }

    private static void Evaluate()
    {
        KeyboardSaved saved = Saved;
        if (!saved.Enabled)
        {
            if (_appliedKey != "")
            {
                _appliedKey = "";
                KeyboardService.ApplyRemaps(null);
                SetActive("", "");
            }

            return;
        }

        List<KeyboardProfile> profiles = saved.EnsureProfiles();
        KeyboardProfile chosen = profiles.First(p => p.IsDefault);
        string reason = "no app of the other profiles is running";

        if (profiles.Any(p => !p.IsDefault && p.Apps.Count > 0))
        {
            HashSet<string> running = MouseProfileService.RunningNames();
            foreach (KeyboardProfile p in profiles.Where(p => !p.IsDefault))
            {
                string? app = p.Apps.FirstOrDefault(a => running.Contains(MouseProfileService.NormalizeApp(a)));
                if (app is not null)
                {
                    chosen = p;
                    reason = app + " is running";
                    break;
                }
            }
        }

        string key = chosen.Name + "|" + string.Join(",", chosen.Keys.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value));
        if (key == _appliedKey)
        {
            return;
        }

        _appliedKey = key;
        KeyboardService.ApplyRemaps(chosen.Keys);
        SetActive(chosen.Name, reason);
    }

    private static void SetActive(string name, string reason)
    {
        bool changed = name != ActiveProfile || reason != ActiveReason;
        ActiveProfile = name;
        ActiveReason = reason;
        if (changed)
        {
            ActiveChanged?.Invoke();
        }
    }
}
