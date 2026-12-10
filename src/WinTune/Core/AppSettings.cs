using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text.Json;

namespace WinTune.Core;

/// <summary>One step of a macro.</summary>
public sealed class MacroStep
{
    /// <summary>Press, Down, Up, Delay, Text, Click, MouseDown, MouseUp.</summary>
    public string Kind { get; set; } = "Press";

    /// <summary>USB keyboard code of the key (Press, Down, Up).</summary>
    public byte Key { get; set; }

    /// <summary>Milliseconds (Delay).</summary>
    public int Ms { get; set; }

    /// <summary>Text typed (Text).</summary>
    public string Text { get; set; } = "";

    /// <summary>Mouse button: 0 left, 1 right, 2 middle, 3 back, 4 forward (Click, MouseDown, MouseUp).</summary>
    public int Button { get; set; }
}

/// <summary>A macro: a sequence of keys, clicks, text and pauses, assigned to a mouse button.</summary>
public sealed class MouseMacro
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = "Macro";

    /// <summary>Once, WhileHeld (repeats while the button is held) or Toggle (repeats until pressed again).</summary>
    public string Mode { get; set; } = "Once";

    public List<MacroStep> Steps { get; set; } = new();
}

/// <summary>A software profile of a mouse: DPI, report rate and buttons, used while one of its apps runs.</summary>
public sealed class SoftwareProfile
{
    public string Name { get; set; } = "Default";

    /// <summary>The default profile is used when no app of the other profiles is running. It always exists.</summary>
    public bool IsDefault { get; set; }

    public int? Dpi { get; set; }

    public int? RateHz { get; set; }

    /// <summary>Actions of the 5 buttons as 8 hex digits each ("" or null = normal function).</summary>
    public string?[] Buttons { get; set; } = new string?[5];

    /// <summary>Program names (for example "cs2" for cs2.exe) that turn this profile on while they run.</summary>
    public List<string> Apps { get; set; } = new();
}

/// <summary>Software settings of a mouse. The profile saved inside the mouse is never changed by these.</summary>
public sealed class MouseSaved
{
    // Values of the first version (one profile only): moved into the default profile when read.
    public int? Dpi { get; set; }

    public int? RateHz { get; set; }

    public string?[]? Buttons { get; set; }

    /// <summary>True: WinTune is in charge of the mouse (software mode).</summary>
    public bool Software { get; set; }

    public List<SoftwareProfile> Profiles { get; set; } = new();

    /// <summary>The profiles, with the default one always present and first.</summary>
    public List<SoftwareProfile> EnsureProfiles()
    {
        if (!Profiles.Any(p => p.IsDefault))
        {
            Profiles.Insert(0, new SoftwareProfile
            {
                Name = "Default",
                IsDefault = true,
                Dpi = Dpi,
                RateHz = RateHz,
                Buttons = Buttons is { Length: 5 } ? Buttons : new string?[5],
            });
            Dpi = null;
            RateHz = null;
            Buttons = null;
        }

        foreach (SoftwareProfile p in Profiles)
        {
            if (p.Buttons is not { Length: 5 })
            {
                p.Buttons = new string?[5];
            }

            p.Apps ??= new List<string>();
        }

        return Profiles;
    }

    [JsonIgnore]
    public SoftwareProfile Default => EnsureProfiles().First(p => p.IsDefault);

    public SoftwareProfile? Find(string? name) => EnsureProfiles().FirstOrDefault(p => p.Name == name);
}

/// <summary>
/// A keyboard profile: the remapped keys, used while one of its apps runs (or always, for the default one).
/// The keys are USB keyboard codes in hex ("39" = Caps lock); the actions use the same format as the mouse buttons.
/// </summary>
public sealed class KeyboardProfile
{
    public string Name { get; set; } = "Default";

    /// <summary>The default profile is used when no app of the other profiles is running. It always exists.</summary>
    public bool IsDefault { get; set; }

    /// <summary>Key (hex USB code) → action (8 hex digits) or macro ("M:" + id).</summary>
    public Dictionary<string, string> Keys { get; set; } = new();

    /// <summary>Program names (for example "cs2" for cs2.exe) that turn this profile on while they run.</summary>
    public List<string> Apps { get; set; } = new();
}

/// <summary>Key remapping of the keyboard: on/off and the profiles. Separate from the mouse profiles.</summary>
public sealed class KeyboardSaved
{
    /// <summary>False: every key works normally (the accented letters are separate and keep working).</summary>
    public bool Enabled { get; set; } = true;

    public List<KeyboardProfile> Profiles { get; set; } = new();

    /// <summary>The profiles, with the default one always present and first.</summary>
    public List<KeyboardProfile> EnsureProfiles()
    {
        if (!Profiles.Any(p => p.IsDefault))
        {
            Profiles.Insert(0, new KeyboardProfile { Name = "Default", IsDefault = true });
        }

        foreach (KeyboardProfile p in Profiles)
        {
            p.Keys ??= new Dictionary<string, string>();
            p.Apps ??= new List<string>();
        }

        return Profiles;
    }

    [JsonIgnore]
    public KeyboardProfile Default => EnsureProfiles().First(p => p.IsDefault);

    public KeyboardProfile? Find(string? name) => EnsureProfiles().FirstOrDefault(p => p.Name == name);
}

/// <summary>Program settings, in %AppData%\WinTune\settings.json.</summary>
public sealed class AppSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>
    /// True: the X button hides the window and WinTune keeps running in the notification area.
    /// False: the X button closes the program.
    /// </summary>
    public bool HideOnClose { get; set; } = true;

    /// <summary>App theme: "System" (follows Windows), "Light" or "Dark".</summary>
    public string Theme { get; set; } = "System";

    /// <summary>The Overview warns when the temporary files take at least this percentage of the system drive.</summary>
    public double TempWarningPercent { get; set; } = 5;

    /// <summary>True: WinTune looks for a new release on GitHub (at most once a day).</summary>
    public bool CheckSelfUpdates { get; set; }

    /// <summary>When WinTune last looked for a new release.</summary>
    public DateTime LastSelfUpdateCheck { get; set; } = DateTime.MinValue;

    /// <summary>True: the accented-letters shortcuts are active (see <see cref="KeyboardService"/>).</summary>
    public bool KeyboardEnabled { get; set; }

    /// <summary>Key held to type the special characters: "RightAlt" or "RightCtrl".</summary>
    public string KeyboardTrigger { get; set; } = KeyboardService.RightAlt;

    /// <summary>Table of the shortcuts.</summary>
    public List<KeyMapping> KeyboardMappings { get; set; } = KeyMapping.Defaults();

    /// <summary>Key remapping and keyboard profiles (see <see cref="KeyboardProfileService"/>).</summary>
    public KeyboardSaved KeyRemap { get; set; } = new();

    /// <summary>Macros that can be assigned to the mouse buttons and to the keyboard keys.</summary>
    public List<MouseMacro> Macros { get; set; } = new();

    /// <summary>
    /// True: the mouse is set with OpenMouse (Devices &amp; Macros, OpenMouse tab) and WinTune leaves it alone:
    /// its Mouse tab is hidden and its software profiles, button actions and DPI changes are paused.
    /// </summary>
    public bool UseOpenMouse { get; set; }

    /// <summary>DPI and report rate chosen in software mode, per mouse name: they are applied again when software mode is turned on.</summary>
    public Dictionary<string, MouseSaved> Mouse { get; set; } = new();

    private static string Path_ => Path.Combine(ProfileService.DataFolder, "settings.json");

    /// <summary>Settings in use, read once at startup.</summary>
    public static AppSettings Current { get; } = Load();

    private static AppSettings Load()
    {
        try
        {
            if (File.Exists(Path_))
            {
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(Path_)) ?? new AppSettings();
            }
        }
        catch (Exception)
        {
            // Damaged file: default values are used.
        }

        return new AppSettings();
    }

    public void Save()
    {
        Directory.CreateDirectory(ProfileService.DataFolder);
        File.WriteAllText(Path_, JsonSerializer.Serialize(this, JsonOptions));
    }
}
