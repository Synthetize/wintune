using System;
using System.Collections.Generic;
using System.Linq;

namespace WinTune.Core;

/// <summary>An action offered in the button editor.</summary>
public sealed record ActionItem(string Name, byte[] Action);

/// <summary>A key of the drawn keyboard.</summary>
public sealed record KeyCap(string Name, byte Code, double Width);

/// <summary>
/// Button actions as they are stored in a mouse profile: 4 bytes per button.
/// 80 01 00 mask = mouse button, 80 02 mod key = keyboard shortcut, 80 03 hi lo = media key,
/// 90 code 00 00 = special function (DPI, profile), FF FF FF FF = disabled, 00 sector 00 offset = macro.
/// </summary>
public static class LogitechButtons
{
    public static readonly string[] ButtonNames = { "Left button", "Right button", "Wheel click", "Back", "Forward" };

    public static readonly string[] MouseNames = { "Left click", "Right click", "Middle click", "Back", "Forward" };

    public static readonly (string Name, byte Code)[] Keys = BuildKeys();

    public static readonly (string Name, int Code)[] Media =
    {
        ("Play / Pause", 0x00CD), ("Next track", 0x00B5), ("Previous track", 0x00B6), ("Stop", 0x00B7),
        ("Mute", 0x00E2), ("Volume up", 0x00E9), ("Volume down", 0x00EA),
        ("Calculator", 0x0192), ("Email", 0x018A), ("My computer", 0x0194),
        ("Browser home", 0x0223), ("Browser back", 0x0224), ("Browser forward", 0x0225),
        ("Browser refresh", 0x0227), ("Browser search", 0x0221),
        ("Brightness up", 0x006F), ("Brightness down", 0x0070),
    };

    public static readonly (string Name, byte Code)[] Specials =
    {
        ("Next DPI", 3), ("Previous DPI", 4), ("Cycle DPI", 5), ("Default DPI", 6), ("DPI shift (hold)", 7),
        ("Next profile", 8), ("Previous profile", 9), ("Cycle profile", 10),
    };

    public static readonly List<ActionItem> MouseItems = MouseNames
        .Select((n, i) => new ActionItem(n, Mouse(i))).ToList();

    public static readonly List<ActionItem> SpecialItems = Specials
        .Select(sp => new ActionItem(sp.Name, Special(sp.Code))).ToList();

    public static readonly List<ActionItem> DisabledItems = new() { new ActionItem("Disabled (does nothing)", Disabled()) };

    public static readonly List<ActionItem> MediaItems = Media
        .Select(m => new ActionItem(m.Name, MediaKey(m.Code))).ToList();

    /// <summary>Common Windows shortcuts, one click each (modifiers: 1 Ctrl, 2 Shift, 4 Alt, 8 Windows).</summary>
    public static readonly List<ActionItem> ShortcutItems = new()
    {
        Sc("Copy", 1, 'C'), Sc("Paste", 1, 'V'), Sc("Cut", 1, 'X'), Sc("Undo", 1, 'Z'), Sc("Redo", 1, 'Y'),
        Sc("Select all", 1, 'A'), Sc("Save", 1, 'S'), Sc("Find", 1, 'F'),
        Sc("New tab", 1, 'T'), Sc("Close tab", 1, 'W'), Sc("Reopen closed tab", 3, 'T'),
        new ActionItem("Next tab", Key(1, 0x2B)), new ActionItem("Refresh (F5)", Key(0, 0x3E)),
        new ActionItem("Switch window (Alt+Tab)", Key(4, 0x2B)), new ActionItem("Task view (Win+Tab)", Key(8, 0x2B)),
        Sc("Show desktop (Win+D)", 8, 'D'), Sc("File Explorer (Win+E)", 8, 'E'), Sc("Lock PC (Win+L)", 8, 'L'),
        Sc("Screenshot (Win+Shift+S)", 10, 'S'), Sc("Clipboard history (Win+V)", 8, 'V'),
        new ActionItem("Close window (Alt+F4)", Key(4, 0x3D)), new ActionItem("Emoji (Win+.)", Key(8, 0x37)),
    };

    /// <summary>US keyboard drawn in the editor, row by row.</summary>
    public static readonly List<KeyCap[]> KeyboardRows = BuildRows();

    private static ActionItem Sc(string name, byte modifiers, char letter) =>
        new(name, Key(modifiers, (byte)(0x04 + letter - 'A')));

    private static List<KeyCap[]> BuildRows()
    {
        static KeyCap K(string name, byte code, double width = 40) => new(name, code, width);
        static byte L(char c) => (byte)(0x04 + c - 'A');

        var rows = new List<KeyCap[]>();
        var r0 = new List<KeyCap> { K("Esc", 0x29, 46) };
        for (int i = 1; i <= 12; i++)
        {
            r0.Add(K("F" + i, (byte)(0x39 + i), 40));
        }

        r0.Add(K("PrtSc", 0x46, 46));
        rows.Add(r0.ToArray());

        var r1 = new List<KeyCap> { K("`", 0x35) };
        for (int i = 1; i <= 9; i++)
        {
            r1.Add(K(i.ToString(), (byte)(0x1D + i)));
        }

        r1.Add(K("0", 0x27));
        r1.Add(K("-", 0x2D));
        r1.Add(K("=", 0x2E));
        r1.Add(K("Backspace", 0x2A, 84));
        rows.Add(r1.ToArray());

        var r2 = new List<KeyCap> { K("Tab", 0x2B, 60) };
        foreach (char c in "QWERTYUIOP")
        {
            r2.Add(K(c.ToString(), L(c)));
        }

        r2.Add(K("[", 0x2F));
        r2.Add(K("]", 0x30));
        r2.Add(K("\\", 0x31, 58));
        rows.Add(r2.ToArray());

        var r3 = new List<KeyCap> { K("Caps", 0x39, 70) };
        foreach (char c in "ASDFGHJKL")
        {
            r3.Add(K(c.ToString(), L(c)));
        }

        r3.Add(K(";", 0x33));
        r3.Add(K("'", 0x34));
        r3.Add(K("Enter", 0x28, 84));
        rows.Add(r3.ToArray());

        var r4 = new List<KeyCap>();
        foreach (char c in "ZXCVBNM")
        {
            r4.Add(K(c.ToString(), L(c)));
        }

        r4.Add(K(",", 0x36));
        r4.Add(K(".", 0x37));
        r4.Add(K("/", 0x38));
        rows.Add(r4.ToArray());

        rows.Add(new[]
        {
            K("Space", 0x2C, 260), K("Left", 0x50, 46), K("Down", 0x51, 46), K("Up", 0x52, 46), K("Right", 0x4F, 46),
        });
        rows.Add(new[]
        {
            K("Ins", 0x49, 46), K("Home", 0x4A, 46), K("PgUp", 0x4B, 46), K("Del", 0x4C, 46), K("End", 0x4D, 46), K("PgDn", 0x4E, 46),
        });
        rows.Add(Enumerable.Range(13, 12).Select(i => K("F" + i, (byte)(0x68 + i - 13), 44)).ToArray());
        return rows;
    }

    /// <summary>Prefix of a button binding that points to a macro (software mode): "M:" + macro id.</summary>
    public const string MacroPrefix = "M:";

    public static string KeyName(byte code) => Keys.FirstOrDefault(k => k.Code == code).Name ?? ("key 0x" + code.ToString("X2"));

    public static MouseMacro? FindMacro(string? binding)
    {
        if (binding is null || !binding.StartsWith(MacroPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        string id = binding.Substring(MacroPrefix.Length);
        return AppSettings.Current.Macros.FirstOrDefault(m => m.Id == id);
    }

    /// <summary>Text of a software binding: a macro, an action, or the normal function of the button.</summary>
    public static string DescribeBinding(string? binding, int index)
    {
        if (binding is not null && binding.StartsWith(MacroPrefix, StringComparison.Ordinal))
        {
            return FindMacro(binding) is MouseMacro macro ? "Macro: " + macro.Name : "Macro (deleted)";
        }

        return Describe(MouseButtonService.DecodeHex(binding) ?? Default(index));
    }

    public static string DescribeStep(MacroStep step) => step.Kind switch
    {
        "Press" => "Press " + KeyName(step.Key),
        "Down" => "Hold down " + KeyName(step.Key),
        "Up" => "Release " + KeyName(step.Key),
        "Delay" => "Wait " + step.Ms + " ms",
        "Text" => "Type \"" + step.Text + "\"",
        "Click" => MouseNames[Math.Clamp(step.Button, 0, 4)],
        "MouseDown" => "Hold down " + MouseNames[Math.Clamp(step.Button, 0, 4)].ToLowerInvariant(),
        "MouseUp" => "Release " + MouseNames[Math.Clamp(step.Button, 0, 4)].ToLowerInvariant(),
        _ => step.Kind,
    };

    /// <summary>
    /// The macro as stored in the mouse memory: 43 mod key = key down, 44 mod key = key up, 40 ms = wait, FF = end.
    /// Only keys and pauses can be stored there; null and a message if the macro has other steps or is too long.
    /// </summary>
    public static byte[]? EncodeOnboard(MouseMacro macro, int capacity, out string? error)
    {
        error = null;
        var bytes = new List<byte>();
        var down = new List<byte>();

        void Key(bool press, byte key)
        {
            // Modifier keys are sent as modifier bits, the others as key codes.
            byte mod = key is >= 0xE0 and <= 0xE7 ? (byte)(1 << (key - 0xE0)) : (byte)0;
            byte code = mod != 0 ? (byte)0 : key;
            bytes.AddRange(new[] { press ? (byte)0x43 : (byte)0x44, mod, code });
            if (press)
            {
                down.Add(key);
            }
            else
            {
                down.Remove(key);
            }
        }

        foreach (MacroStep step in macro.Steps)
        {
            switch (step.Kind)
            {
                case "Press":
                    Key(true, step.Key);
                    bytes.AddRange(new byte[] { 0x40, 0x00, 0x0A });
                    Key(false, step.Key);
                    break;
                case "Down":
                    Key(true, step.Key);
                    break;
                case "Up":
                    Key(false, step.Key);
                    break;
                case "Delay":
                    int ms = Math.Clamp(step.Ms, 1, 65535);
                    bytes.AddRange(new[] { (byte)0x40, (byte)(ms >> 8), (byte)ms });
                    break;
                default:
                    error = "The macro \"" + macro.Name + "\" has a step that cannot be stored in the mouse (" + DescribeStep(step)
                        + "). Only keys and pauses can: keep it in software mode.";
                    return null;
            }
        }

        foreach (byte key in down.ToList())
        {
            Key(false, key);
        }

        bytes.Add(0xFF);
        if (bytes.Count > capacity)
        {
            error = "The macro \"" + macro.Name + "\" is too long for the mouse memory (" + bytes.Count + " of " + capacity + " bytes).";
            return null;
        }

        return bytes.ToArray();
    }

    public static byte[] Mouse(int index) => new byte[] { 0x80, 0x01, 0x00, (byte)(1 << index) };

    public static byte[] Key(byte modifiers, byte key) => new byte[] { 0x80, 0x02, modifiers, key };

    public static byte[] MediaKey(int code) => new byte[] { 0x80, 0x03, (byte)(code >> 8), (byte)code };

    public static byte[] Special(byte code) => new byte[] { 0x90, code, 0x00, 0x00 };

    public static byte[] Disabled() => new byte[] { 0xFF, 0xFF, 0xFF, 0xFF };

    /// <summary>The standard action of a button (what the button does without any change).</summary>
    public static byte[] Default(int index) => Mouse(index);

    public static string Describe(byte[] a)
    {
        if (a.Length < 4)
        {
            return "?";
        }

        if (a.All(b => b == 0xFF))
        {
            return "Disabled";
        }

        if (a[0] == 0x80 && a[1] == 0x01)
        {
            for (int i = 0; i < MouseNames.Length; i++)
            {
                if (a[3] == 1 << i)
                {
                    return MouseNames[i];
                }
            }
        }

        if (a[0] == 0x80 && a[1] == 0x02)
        {
            string prefix = ((a[2] & 1) != 0 ? "Ctrl+" : "") + ((a[2] & 2) != 0 ? "Shift+" : "")
                + ((a[2] & 4) != 0 ? "Alt+" : "") + ((a[2] & 8) != 0 ? "Win+" : "");
            string key = Keys.FirstOrDefault(k => k.Code == a[3]).Name ?? ("key 0x" + a[3].ToString("X2"));
            return prefix + key;
        }

        if (a[0] == 0x80 && a[1] == 0x03)
        {
            int code = (a[2] << 8) | a[3];
            return Media.FirstOrDefault(m => m.Code == code).Name ?? ("Media 0x" + code.ToString("X4"));
        }

        if (a[0] == 0x90)
        {
            return Specials.FirstOrDefault(s => s.Code == a[1]).Name ?? ("Function 0x" + a[1].ToString("X2"));
        }

        if (a[0] == 0x00)
        {
            return "Macro (in the mouse)";
        }

        return BitConverter.ToString(a);
    }

    private static (string, byte)[] BuildKeys()
    {
        var keys = new List<(string, byte)>();
        for (int i = 0; i < 26; i++)
        {
            keys.Add((((char)('A' + i)).ToString(), (byte)(0x04 + i)));
        }

        for (int i = 1; i <= 9; i++)
        {
            keys.Add((i.ToString(), (byte)(0x1D + i)));
        }

        keys.Add(("0", 0x27));
        keys.AddRange(new (string, byte)[]
        {
            ("Enter", 0x28), ("Escape", 0x29), ("Backspace", 0x2A), ("Tab", 0x2B), ("Space", 0x2C),
            ("Insert", 0x49), ("Home", 0x4A), ("Page up", 0x4B), ("Delete", 0x4C), ("End", 0x4D), ("Page down", 0x4E),
            ("Right arrow", 0x4F), ("Left arrow", 0x50), ("Down arrow", 0x51), ("Up arrow", 0x52), ("Print screen", 0x46),
            ("`", 0x35), ("-", 0x2D), ("=", 0x2E), ("[", 0x2F), ("]", 0x30), ("\\", 0x31), (";", 0x33), ("'", 0x34),
            (",", 0x36), (".", 0x37), ("/", 0x38), ("Caps lock", 0x39), ("Pause", 0x48), ("Scroll lock", 0x47),
            ("Menu", 0x65), ("Num lock", 0x53), ("Num /", 0x54), ("Num *", 0x55), ("Num -", 0x56), ("Num +", 0x57),
            ("Num 0", 0x62), ("Num .", 0x63),
            ("Left Ctrl", 0xE0), ("Left Shift", 0xE1), ("Left Alt", 0xE2), ("Left Windows", 0xE3),
            ("Right Ctrl", 0xE4), ("Right Shift", 0xE5), ("Right Alt", 0xE6), ("Right Windows", 0xE7),
        });
        for (int i = 1; i <= 9; i++)
        {
            keys.Add(("Num " + i, (byte)(0x59 + i - 1)));
        }

        for (int i = 13; i <= 24; i++)
        {
            keys.Add(("F" + i, (byte)(0x68 + i - 13)));
        }
        for (int i = 1; i <= 12; i++)
        {
            keys.Add(("F" + i, (byte)(0x39 + i)));
        }

        return keys.ToArray();
    }
}
