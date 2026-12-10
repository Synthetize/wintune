using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using HidSharp;

namespace WinTune.Core;

/// <summary>A profile saved inside the mouse (one memory sector).</summary>
public sealed class LogitechProfile
{
    public int Sector { get; init; }

    public string Name { get; init; } = "";

    public override string ToString() => Name;
}

/// <summary>A Logitech device found through HID++ (a mouse behind a USB receiver, or connected directly).</summary>
public sealed class LogitechDevice
{
    public LogitechDevice(HidDevice channel, byte index)
    {
        Channel = channel;
        Index = index;
    }

    public HidDevice Channel { get; }

    /// <summary>HID++ device index: 1..6 behind a receiver, 0xFF if connected directly.</summary>
    public byte Index { get; }

    public string Name { get; set; } = "Logitech device";

    public string Protocol { get; set; } = "";

    /// <summary>Feature ID to the index used in the requests.</summary>
    public Dictionary<int, byte> Features { get; } = new();

    public int? BatteryPercent { get; set; }

    public string BatteryState { get; set; } = "";

    public int? Dpi { get; set; }

    public int DpiMin { get; set; }

    public int DpiMax { get; set; }

    public int DpiStep { get; set; } = 50;

    public List<int> ReportRatesHz { get; } = new();

    public int? ReportRateHz { get; set; }

    /// <summary>The newer DPI feature (0x2202, per-axis DPI and lift-off distance) is used instead of 0x2201.</summary>
    public bool ExtendedDpi => Features.ContainsKey(LogitechService.ExtendedAdjustableDpi);

    /// <summary>The newer report rate feature (0x8061, up to 8000 Hz) is used instead of 0x8060.</summary>
    public bool ExtendedRate => Features.ContainsKey(LogitechService.ExtendedReportRate);

    /// <summary>Lift-off distance byte read from the mouse (extended DPI only), written back unchanged.</summary>
    public byte? DpiLod { get; set; }

    /// <summary>Profiles saved inside the mouse that are turned on (empty if they could not be read).</summary>
    public List<LogitechProfile> Profiles { get; } = new();

    public int ProfileFormat { get; set; }

    public int ButtonCount { get; set; } = 5;

    public int SectorCount { get; set; } = 16;

    public int SectorSize { get; set; }

    public int CurrentSector { get; set; }

    /// <summary>The mouse has a profile saved inside it (feature 0x8100).</summary>
    public bool HasProfiles => Features.ContainsKey(LogitechService.OnboardProfiles);

    /// <summary>True: the software (WinTune) is in charge. False: the profile inside the mouse is. Null: unknown.</summary>
    public bool? SoftwareMode { get; set; }

    public bool HasDpi => ExtendedDpi || Features.ContainsKey(LogitechService.AdjustableDpi);

    public bool HasReportRate => ReportRatesHz.Count > 0;

    /// <summary>Raw answers of the mouse while reading DPI and report rate, shown in the technical details.</summary>
    public List<string> Trace { get; } = new();

    public string FeatureList => string.Join(", ", Features.Keys.OrderBy(k => k).Select(k => "0x" + k.ToString("X4")));
}

/// <summary>
/// Talks to Logitech mice with the HID++ 2.0 protocol over the vendor HID interface (the one the receiver exposes).
/// It reads the battery, DPI and report rate and can change the last two. The protocol is documented by the
/// Solaar and OpenLogi projects; this is an independent implementation in C#.
/// </summary>
public static class LogitechService
{
    public const int AdjustableDpi = 0x2201;
    public const int ExtendedAdjustableDpi = 0x2202;
    public const int ReportRate = 0x8060;
    public const int ExtendedReportRate = 0x8061;
    public const int OnboardProfiles = 0x8100;

    // Extended report rate: index = value sent to the mouse (0 = 125 Hz ... 6 = 8000 Hz).
    private static readonly int[] ExtendedRatesHz = { 125, 250, 500, 1000, 2000, 4000, 8000 };
    public const int UnifiedBattery = 0x1004;
    public const int BatteryStatus = 0x1000;
    public const int DeviceName = 0x0005;
    public const int FeatureSet = 0x0001;

    private const int VendorId = 0x046D;
    private const byte SoftwareId = 0x0A;

    /// <summary>The mouse found by the last search (used by the buttons that change the DPI).</summary>
    public static LogitechDevice? Current { get; private set; }

    public static Task<List<LogitechDevice>> ScanAsync() => Task.Run(() =>
    {
        List<LogitechDevice> found = Scan();
        Current = found.FirstOrDefault(d => d.HasDpi);
        return found;
    });

    /// <summary>DPI and profile functions assigned to a button in software mode (DPI steps: 400, 800, 1600, 3200).</summary>
    public static async Task HandleSpecialAsync(byte code)
    {
        LogitechDevice? device = Current;
        if (device is null || !device.HasDpi)
        {
            return;
        }

        int[] steps = { 400, 800, 1600, 3200 };
        int now = device.Dpi ?? 800;
        int target = code switch
        {
            3 or 5 => steps.FirstOrDefault(s => s > now, steps[0]),
            4 => steps.LastOrDefault(s => s < now, steps[^1]),
            6 => 800,
            _ => 0,
        };

        if (target > 0)
        {
            await SetDpiAsync(device, target);
        }
    }

    private static List<LogitechDevice> Scan()
    {
        var found = new List<LogitechDevice>();

        // The HID++ interface with 20-byte reports (report ID 0x11) is the one used for the requests.
        List<HidDevice> channels = DeviceList.Local.GetHidDevices(VendorId)
            .Where(d => SafeLength(d, output: true) == 20 && SafeLength(d, output: false) == 20)
            .ToList();

        foreach (HidDevice channel in channels)
        {
            using Channel? ch = Channel.Open(channel);
            if (ch is null)
            {
                continue;
            }

            foreach (byte index in new byte[] { 1, 2, 3, 4, 5, 6, 0xFF })
            {
                byte[]? ping = ch.Request(index, 0x00, 1);
                if (ping is null)
                {
                    continue;
                }

                var device = new LogitechDevice(channel, index) { Protocol = ping[4] + "." + ping[5] };
                ReadDevice(ch, device);

                // The same device can appear on more than one interface: it is listed once.
                if (!found.Any(f => f.Name == device.Name && f.Features.Count == device.Features.Count))
                {
                    found.Add(device);
                }
            }
        }

        return found;
    }

    private static int SafeLength(HidDevice device, bool output)
    {
        try
        {
            return output ? device.GetMaxOutputReportLength() : device.GetMaxInputReportLength();
        }
        catch
        {
            return 0;
        }
    }

    private static void ReadDevice(Channel ch, LogitechDevice device)
    {
        // All the features of the device (the table with the index of each one).
        byte[]? setIndex = ch.Request(device.Index, 0x00, 0, new byte[] { 0x00, 0x01 });
        if (setIndex is not null && setIndex[4] != 0)
        {
            byte featureSet = setIndex[4];
            byte[]? count = ch.Request(device.Index, featureSet, 0);
            if (count is not null)
            {
                device.Features[FeatureSet] = featureSet;
                for (int i = 1; i <= count[4] && i < 64; i++)
                {
                    byte[]? id = ch.Request(device.Index, featureSet, 1, new[] { (byte)i });
                    if (id is not null)
                    {
                        int featureId = (id[4] << 8) | id[5];
                        if (featureId != 0)
                        {
                            device.Features[featureId] = (byte)i;
                        }
                    }
                }
            }
        }

        device.Name = ReadName(ch, device) ?? "Logitech device";
        ReadBattery(ch, device);
        ReadMode(ch, device);
        ReadProfiles(ch, device);
        ReadDpi(ch, device);
        ReadReportRate(ch, device);
    }

    // ---- Profiles saved inside the mouse (feature 0x8100) ----------------------------------------------------
    // Functions: 0 = description, 4 = current profile, 5 = read memory, 6 = start writing, 7 = write 16 bytes, 8 = end writing.
    // Memory is divided into sectors: sector 0 lists the profiles, each profile is one sector ending with a CRC-16.

    private static void ReadProfiles(Channel ch, LogitechDevice device)
    {
        device.Profiles.Clear();
        if (!device.Features.TryGetValue(OnboardProfiles, out byte feature))
        {
            return;
        }

        try
        {
            byte[]? description = ch.Request(device.Index, feature, 0);
            device.Trace.Add("Profiles description: " + Hex(description));
            if (description is null)
            {
                return;
            }

            device.ProfileFormat = description[5];
            device.ButtonCount = description[9];
            device.SectorCount = description[10] > 0 ? description[10] : 16;
            device.SectorSize = (description[11] << 8) | description[12];
            if (device.SectorSize < 64 || device.SectorSize > 512)
            {
                return;
            }

            byte[]? current = ch.Request(device.Index, feature, 4);
            device.CurrentSector = current is null ? 0 : (current[4] << 8) | current[5];

            byte[]? directory = ReadSector(ch, device, feature, 0);
            if (directory is null)
            {
                device.Trace.Add("Profiles directory: no answer");
                return;
            }

            int number = 0;
            for (int i = 0; i + 3 < device.SectorSize - 2; i += 4)
            {
                int sector = (directory[i] << 8) | directory[i + 1];
                if (sector == 0xFFFF || sector == 0)
                {
                    break;
                }

                number++;
                if (directory[i + 2] is 0 or 0xFF)
                {
                    continue;
                }

                byte[]? data = ReadSector(ch, device, feature, sector);
                string name = data is null ? "" : ProfileName(data);
                device.Profiles.Add(new LogitechProfile
                {
                    Sector = sector,
                    Name = "Profile " + number + (name.Length > 0 ? " - " + name : ""),
                });
            }

            device.Trace.Add("Profiles: " + string.Join(", ", device.Profiles.Select(p => p.Name + " @" + p.Sector.ToString("X4"))));
        }
        catch (Exception ex)
        {
            device.Trace.Add("Profiles error: " + ex.Message);
        }
    }

    private static string ProfileName(byte[] data)
    {
        if (data.Length < 208 || data[160] == 0xFF)
        {
            return "";
        }

        return Encoding.Unicode.GetString(data, 160, 48).Split('\0')[0].Trim();
    }

    private static byte[]? ReadSector(Channel ch, LogitechDevice device, byte feature, int sector)
    {
        var data = new byte[device.SectorSize];
        for (int start = 0; start < data.Length; start += 16)
        {
            // The last block of 16 bytes ends exactly at the end of the sector (the mouse refuses to read past it).
            int offset = Math.Min(start, data.Length - 16);
            byte[]? part = ch.Request(device.Index, feature, 5, new[] { (byte)(sector >> 8), (byte)sector, (byte)(offset >> 8), (byte)offset });
            if (part is null)
            {
                device.Trace.Add("Read sector " + sector.ToString("X4") + " at " + offset + ": error " + ch.LastError);
                return null;
            }

            Array.Copy(part, 4, data, offset, 16);
        }

        return data;
    }

    private static bool WriteSector(Channel ch, LogitechDevice device, byte feature, int sector, byte[] data)
    {
        int size = data.Length;
        if (ch.Request(device.Index, feature, 6, new[] { (byte)(sector >> 8), (byte)sector, (byte)0, (byte)0, (byte)(size >> 8), (byte)size }) is null)
        {
            return false;
        }

        for (int offset = 0; offset < size; offset += 16)
        {
            var chunk = new byte[16];
            Array.Copy(data, offset, chunk, 0, Math.Min(16, size - offset));
            if (ch.Request(device.Index, feature, 7, chunk) is null)
            {
                return false;
            }
        }

        return ch.Request(device.Index, feature, 8) is not null;
    }

    /// <summary>CRC-16/CCITT-FALSE (start 0xFFFF, polynomial 0x1021): the last two bytes of a sector, big-endian.</summary>
    private static ushort Crc(byte[] data, int length)
    {
        ushort crc = 0xFFFF;
        for (int i = 0; i < length; i++)
        {
            crc ^= (ushort)(data[i] << 8);
            for (int bit = 0; bit < 8; bit++)
            {
                crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x1021) : (ushort)(crc << 1);
            }
        }

        return crc;
    }

    /// <summary>
    /// Writes DPI and report rate into a profile saved in the mouse, so the mouse keeps them without WinTune.
    /// The sector is backed up to a file first, checked with its CRC, and read back after writing.
    /// Returns an error message (or null) and the path of the backup.
    /// </summary>
    public static Task<(string? Error, string? Backup)> SaveProfileAsync(
        LogitechDevice device, LogitechProfile profile, int dpi, int rateHz, byte[]?[]? buttons = null, Dictionary<int, byte[]>? macros = null) =>
        Task.Run(() =>
        {
            // Macros first: each goes into its own macro sector and the button points to it.
            if (macros is { Count: > 0 })
            {
                buttons ??= new byte[]?[5];
                string? macroError = WriteMacros(device, profile, macros, buttons);
                if (macroError is not null)
                {
                    return (macroError, (string?)null);
                }
            }

            return SaveValues(device, profile, dpi, rateHz, buttons);
        });

    /// <summary>Writes a macro in the mouse memory and assigns it to a button of a profile.</summary>
    public static Task<(string? Error, string? Backup)> SetMacroButtonAsync(LogitechDevice device, LogitechProfile profile, int index, byte[] items) =>
        Task.Run(() =>
        {
            var actions = new byte[]?[5];
            string? error = WriteMacros(device, profile, new Dictionary<int, byte[]> { [index] = items }, actions);
            if (error is not null)
            {
                return (error, (string?)null);
            }

            byte[] action = actions[index]!;
            return Modify(device, profile, data => Array.Copy(action, 0, data, 48 + 4 * index, 4));
        });

    /// <summary>Space for one macro in a sector (the last two bytes are the check).</summary>
    public static int MacroCapacity(LogitechDevice device) => Math.Max(0, (device.SectorSize > 0 ? device.SectorSize : 255) - 2);

    /// <summary>
    /// Writes macros (index of the button to its bytes) into free macro sectors (6 and up) and puts the macro
    /// action (00 sector 00 00) in <paramref name="actions"/>. Sectors used by buttons of the other profiles are kept.
    /// </summary>
    private static string? WriteMacros(LogitechDevice device, LogitechProfile profile, Dictionary<int, byte[]> macros, byte[]?[] actions)
    {
        if (!device.Features.TryGetValue(OnboardProfiles, out byte feature) || device.ProfileFormat != 7)
        {
            return "This mouse does not support macros in its memory.";
        }

        using Channel? ch = Channel.Open(device.Channel);
        if (ch is null)
        {
            return "The device could not be opened. Close Logitech G HUB or Options+ and try again.";
        }

        var used = new HashSet<int>();
        byte[]? current = null;
        foreach (LogitechProfile p in device.Profiles)
        {
            byte[]? data = ReadSector(ch, device, feature, p.Sector);
            if (data is null)
            {
                return "The profiles could not be read from the mouse: no macro was written.";
            }

            if (p.Sector == profile.Sector)
            {
                current = data;
            }

            for (int i = 0; i < Math.Clamp(device.ButtonCount, 1, 8); i++)
            {
                int at = 48 + 4 * i;
                if (data[at] == 0x00 && !(p.Sector == profile.Sector && macros.ContainsKey(i)))
                {
                    used.Add(data[at + 1]);
                }
            }
        }

        int size = device.SectorSize;
        foreach ((int index, byte[] items) in macros)
        {
            int sector = -1;
            int at = 48 + 4 * index;
            if (current is not null && current[at] == 0x00 && current[at + 1] >= 6 && !used.Contains(current[at + 1]))
            {
                sector = current[at + 1];
            }

            if (sector < 0)
            {
                sector = Enumerable.Range(6, Math.Max(0, device.SectorCount - 6)).Where(s => !used.Contains(s)).DefaultIfEmpty(-1).First();
            }

            if (sector < 0)
            {
                return "There is no free macro memory left in the mouse.";
            }

            used.Add(sector);
            byte[] data = Enumerable.Repeat((byte)0xFF, size).ToArray();
            Array.Copy(items, data, Math.Min(items.Length, size - 2));
            ushort crc = Crc(data, size - 2);
            data[size - 2] = (byte)(crc >> 8);
            data[size - 1] = (byte)crc;

            bool written = WriteSector(ch, device, feature, sector, data);
            if (!written && device.SoftwareMode == true)
            {
                ch.Request(device.Index, feature, 1, new byte[] { 1 });
                written = WriteSector(ch, device, feature, sector, data);
                ch.Request(device.Index, feature, 1, new byte[] { 2 });
            }

            byte[]? check = written ? ReadSector(ch, device, feature, sector) : null;
            if (check is null || !check.AsSpan().SequenceEqual(data))
            {
                return "The macro could not be written in the mouse memory (error " + ch.LastError + ").";
            }

            actions[index] = new byte[] { 0x00, (byte)sector, 0x00, 0x00 };
        }

        return null;
    }

    private static (string? Error, string? Backup) SaveValues(LogitechDevice device, LogitechProfile profile, int dpi, int rateHz, byte[]?[]? buttons) =>
        Modify(device, profile, data =>
        {
            // The buttons set in software mode (4 bytes each) are stored too.
            if (buttons is not null)
            {
                for (int i = 0; i < buttons.Length && i < 5; i++)
                {
                    if (buttons[i] is byte[] action && action.Length == 4)
                    {
                        Array.Copy(action, 0, data, 48 + 4 * i, 4);
                    }
                }
            }

            // Report rate: bytes 0 and 1 together. DPI: X and Y (little-endian) of the default DPI level.
            int rateIndex = Array.IndexOf(ExtendedRatesHz, rateHz);
            if (rateIndex >= 0)
            {
                data[0] = (byte)rateIndex;
                data[1] = (byte)rateIndex;
            }

            int level = data[2] <= 4 ? data[2] : 0;
            int at = 4 + 5 * level;
            data[at] = (byte)(dpi & 0xFF);
            data[at + 1] = (byte)(dpi >> 8);
            data[at + 2] = (byte)(dpi & 0xFF);
            data[at + 3] = (byte)(dpi >> 8);
        });

    /// <summary>Reads the actions of the buttons of a profile (4 bytes each).</summary>
    public static Task<(byte[][]? Actions, string? Error)> ReadButtonsAsync(LogitechDevice device, LogitechProfile profile) => Task.Run(() =>
    {
        if (!device.Features.TryGetValue(OnboardProfiles, out byte feature))
        {
            return ((byte[][]?)null, (string?)"This mouse has no saved profiles.");
        }

        using Channel? ch = Channel.Open(device.Channel);
        byte[]? data = ch is null ? null : ReadSector(ch, device, feature, profile.Sector);
        if (data is null)
        {
            return (null, "The profile could not be read from the mouse.");
        }

        int count = Math.Clamp(device.ButtonCount, 1, 8);
        var actions = new byte[count][];
        for (int i = 0; i < count; i++)
        {
            actions[i] = data.Skip(48 + 4 * i).Take(4).ToArray();
        }

        return (actions, null);
    });

    /// <summary>Writes the action of one button into a profile of the mouse.</summary>
    public static Task<(string? Error, string? Backup)> SetButtonAsync(LogitechDevice device, LogitechProfile profile, int index, byte[] action) =>
        Task.Run(() => Modify(device, profile, data => Array.Copy(action, 0, data, 48 + 4 * index, 4)));

    private static (string? Error, string? Backup) Modify(LogitechDevice device, LogitechProfile profile, Action<byte[]> change)
    {
        if (!device.Features.TryGetValue(OnboardProfiles, out byte feature))
        {
            return ("This mouse has no saved profiles.", null);
        }

        if (device.ProfileFormat != 7)
        {
            return ("The profile format of this mouse (" + device.ProfileFormat + ") is not supported yet: nothing was written.", null);
        }

        using Channel? ch = Channel.Open(device.Channel);
        if (ch is null)
        {
            return ("The device could not be opened. Close Logitech G HUB or Options+ and try again.", null);
        }

        byte[]? original = ReadSector(ch, device, feature, profile.Sector);
        if (original is null)
        {
            return ("The profile could not be read from the mouse.", null);
        }

        int size = original.Length;
        if (Crc(original, size - 2) != ((original[size - 2] << 8) | original[size - 1]))
        {
            return ("The profile in the mouse does not pass its check: nothing was written.", null);
        }

        string folder = Path.Combine(ProfileService.DataFolder, "mouse-backups");
        Directory.CreateDirectory(folder);
        string backup = Path.Combine(folder, "profile-" + profile.Sector.ToString("X4") + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bin");
        File.WriteAllBytes(backup, original);

        byte[] data = (byte[])original.Clone();
        change(data);

        ushort crc = Crc(data, size - 2);
        data[size - 2] = (byte)(crc >> 8);
        data[size - 1] = (byte)crc;

        bool wasSoftware = device.SoftwareMode == true;
        bool written = WriteSector(ch, device, feature, profile.Sector, data);
        if (!written && wasSoftware)
        {
            // Some mice accept writes only while their own profile is in charge.
            ch.Request(device.Index, feature, 1, new byte[] { 1 });
            written = WriteSector(ch, device, feature, profile.Sector, data);
            ch.Request(device.Index, feature, 1, new byte[] { 2 });
        }

        if (!written)
        {
            return ("The mouse did not accept the write (error " + ch.LastError + "). Backup: " + backup, backup);
        }

        byte[]? check = ReadSector(ch, device, feature, profile.Sector);
        if (check is null || !check.AsSpan().SequenceEqual(data))
        {
            WriteSector(ch, device, feature, profile.Sector, original);
            return ("The check after writing failed: the previous profile was restored. Backup: " + backup, backup);
        }

        // The mouse reads the profile again when it is selected: this makes the change work right away.
        if (device.SoftwareMode != true)
        {
            byte[]? reload = ch.Request(device.Index, feature, 3, new[] { (byte)(profile.Sector >> 8), (byte)profile.Sector });
            device.Trace.Add("Reload profile " + profile.Sector.ToString("X4") + ": " + Hex(reload) + " (error " + ch.LastError + ")");
        }

        return (null, backup);
    }

    private static string? ReadName(Channel ch, LogitechDevice device)
    {
        if (!device.Features.TryGetValue(DeviceName, out byte feature))
        {
            return null;
        }

        byte[]? count = ch.Request(device.Index, feature, 0);
        if (count is null || count[4] == 0)
        {
            return null;
        }

        var name = new StringBuilder();
        while (name.Length < count[4] && name.Length < 64)
        {
            byte[]? chunk = ch.Request(device.Index, feature, 1, new[] { (byte)name.Length });
            if (chunk is null)
            {
                break;
            }

            int before = name.Length;
            for (int i = 4; i < chunk.Length && name.Length < count[4]; i++)
            {
                if (chunk[i] == 0)
                {
                    break;
                }

                name.Append((char)chunk[i]);
            }

            if (name.Length == before)
            {
                break;
            }
        }

        return name.Length > 0 ? name.ToString() : null;
    }

    // Feature 0x8100, function 2 = current mode (1 = profile inside the mouse, 2 = software), function 1 = set it.
    private static void ReadMode(Channel ch, LogitechDevice device)
    {
        if (device.Features.TryGetValue(OnboardProfiles, out byte feature))
        {
            byte[]? mode = ch.Request(device.Index, feature, 2);
            device.Trace.Add("Mode: " + Hex(mode));
            device.SoftwareMode = mode is null ? null : mode[4] == 2;
        }
    }

    /// <summary>Reads DPI and report rate again from the mouse (after a mode change).</summary>
    public static Task RefreshValuesAsync(LogitechDevice device) => Task.Run(() =>
    {
        using Channel? ch = Channel.Open(device.Channel);
        if (ch is null)
        {
            return;
        }

        device.ReportRatesHz.Clear();
        device.DpiMin = 0;
        device.DpiMax = 0;
        if (device.Trace.Count > 40)
        {
            device.Trace.RemoveRange(0, device.Trace.Count - 20);
        }

        ReadMode(ch, device);
        ReadDpi(ch, device);
        ReadReportRate(ch, device);
    });

    /// <summary>
    /// Reads the mode of the mouse again: true = software, false = the profile saved in the mouse.
    /// Null: no answer (receiver unplugged, mouse off or asleep, device gone after a restart or sleep).
    /// </summary>
    public static Task<bool?> ReadSoftwareModeAsync(LogitechDevice device) => Task.Run(() =>
    {
        if (!device.Features.TryGetValue(OnboardProfiles, out byte feature))
        {
            return (bool?)true;
        }

        using Channel? ch = Channel.Open(device.Channel);
        byte[]? mode = ch?.Request(device.Index, feature, 2);
        if (mode is null)
        {
            return null;
        }

        device.SoftwareMode = mode[4] == 2;
        return device.SoftwareMode;
    });

    /// <summary>Switches between the profile saved in the mouse (false) and the software control (true).</summary>
    public static Task<string?> SetSoftwareModeAsync(LogitechDevice device, bool software) => Task.Run(() =>
    {
        if (!device.Features.TryGetValue(OnboardProfiles, out byte feature))
        {
            return (string?)"This mouse has no saved profile.";
        }

        using Channel? ch = Channel.Open(device.Channel);
        if (ch is null)
        {
            return "The device could not be opened. Close Logitech G HUB or Options+ and try again.";
        }

        if (ch.Request(device.Index, feature, 1, new[] { software ? (byte)2 : (byte)1 }) is null)
        {
            return "The mouse did not accept the change (error " + ch.LastError + ").";
        }

        byte[]? now = ch.Request(device.Index, feature, 2);
        device.SoftwareMode = now is null ? software : now[4] == 2;
        return device.SoftwareMode == software ? null : "The mouse stayed in the other mode.";
    });

    private static void ReadBattery(Channel ch, LogitechDevice device)
    {
        if (device.Features.TryGetValue(UnifiedBattery, out byte unified))
        {
            byte[]? r = ch.Request(device.Index, unified, 1);
            if (r is not null)
            {
                device.BatteryPercent = r[4];
                device.BatteryState = r[6] switch
                {
                    1 or 2 => "charging",
                    3 => "charged",
                    _ => "",
                };
            }
        }
        else if (device.Features.TryGetValue(BatteryStatus, out byte legacy))
        {
            byte[]? r = ch.Request(device.Index, legacy, 0);
            if (r is not null)
            {
                device.BatteryPercent = r[4];
                device.BatteryState = r[6] is 1 or 2 or 4 ? "charging" : "";
            }
        }
    }

    private static void ReadDpi(Channel ch, LogitechDevice device)
    {
        if (device.Features.TryGetValue(ExtendedAdjustableDpi, out byte extended))
        {
            ReadExtendedDpi(ch, device, extended);
            return;
        }

        if (!device.Features.TryGetValue(AdjustableDpi, out byte feature))
        {
            return;
        }

        byte[]? list = ch.Request(device.Index, feature, 1, new byte[] { 0 });
        if (list is not null)
        {
            ParseDpiList(device, list, 5);
        }

        byte[]? current = ch.Request(device.Index, feature, 2, new byte[] { 0 });
        if (current is not null)
        {
            device.Dpi = (current[5] << 8) | current[6];
        }
    }

    /// <summary>Possible values: a list, or ranges written as "from, step marker (0xE000 + step), to".</summary>
    private static void ParseDpiList(LogitechDevice device, byte[] list, int start)
    {
        var values = new List<int>();
        for (int i = start; i + 1 < list.Length; i += 2)
        {
            int word = (list[i] << 8) | list[i + 1];
            if (word == 0)
            {
                break;
            }

            values.Add(word);
        }

        int step = values.FirstOrDefault(v => v >= 0xE000);
        if (step != 0)
        {
            device.DpiStep = Math.Max(1, step - 0xE000);
            List<int> plain = values.Where(v => v < 0xE000).ToList();
            if (plain.Count > 0)
            {
                device.DpiMin = device.DpiMax > 0 ? Math.Min(device.DpiMin, plain.Min()) : plain.Min();
                device.DpiMax = Math.Max(device.DpiMax, plain.Max());
            }
        }
        else if (values.Count > 0)
        {
            device.DpiMin = device.DpiMax > 0 ? Math.Min(device.DpiMin, values.Min()) : values.Min();
            device.DpiMax = Math.Max(device.DpiMax, values.Max());
            device.DpiStep = 50;
        }
    }

    // Feature 0x2202: functions 1 = axes, 2 = list of DPI values, 5 = read, 6 = write. The first parameter is the sensor.
    private static void ReadExtendedDpi(Channel ch, LogitechDevice device, byte feature)
    {
        // DPI values of the X axis (sensor 0, page 0).
        // The list may be longer than one answer: it is read page by page and the ranges are merged.
        string previous = "";
        for (byte page = 0; page < 6; page++)
        {
            byte[]? list = ch.Request(device.Index, feature, 2, new byte[] { 0, 0, page });
            device.Trace.Add("DPI list page " + page + ": " + Hex(list));
            if (list is null || Hex(list) == previous)
            {
                break;
            }

            previous = Hex(list);
            ParseDpiList(device, list, 7);
        }

        // The extended feature allows steps of 1: the mouse itself refuses a value it does not support.
        device.DpiStep = 1;

        // Current values: X at bytes 5-6, Y at 9-10, lift-off distance at 13.
        byte[]? current = ch.Request(device.Index, feature, 5, new byte[] { 0 });
        device.Trace.Add("DPI now: " + Hex(current));
        if (current is not null)
        {
            device.Dpi = (current[5] << 8) | current[6];
            device.DpiLod = current[13];
        }
    }

    private static string Hex(byte[]? data) => data is null ? "no answer" : BitConverter.ToString(data, 4);

    private static void ReadReportRate(Channel ch, LogitechDevice device)
    {
        if (device.Features.TryGetValue(ExtendedReportRate, out byte extended))
        {
            // Function 1: rates of the current connection (bit n = rate n), function 2: current rate.
            byte[]? rates = ch.Request(device.Index, extended, 1, new byte[] { 0, 0, 0 });
            device.Trace.Add("Rate list: " + Hex(rates));
            if (rates is not null)
            {
                for (int bit = 0; bit < ExtendedRatesHz.Length; bit++)
                {
                    if ((rates[5] & (1 << bit)) != 0)
                    {
                        device.ReportRatesHz.Add(ExtendedRatesHz[bit]);
                    }
                }
            }

            byte[]? now = ch.Request(device.Index, extended, 2, new[] { ConnectionType(device), (byte)0, (byte)0 });
            device.Trace.Add("Rate now: " + Hex(now));
            if (now is not null && now[4] < ExtendedRatesHz.Length)
            {
                device.ReportRateHz = ExtendedRatesHz[now[4]];
            }

            return;
        }

        if (!device.Features.TryGetValue(ReportRate, out byte feature))
        {
            return;
        }

        // Bit n of the mask: the interval of n + 1 ms (bit 0 = 1000 Hz).
        byte[]? list = ch.Request(device.Index, feature, 0);
        if (list is not null)
        {
            for (int bit = 0; bit < 8; bit++)
            {
                if ((list[4] & (1 << bit)) != 0)
                {
                    device.ReportRatesHz.Add(1000 / (bit + 1));
                }
            }
        }

        byte[]? current = ch.Request(device.Index, feature, 1);
        if (current is not null && current[4] > 0)
        {
            device.ReportRateHz = 1000 / current[4];
        }
    }

    /// <summary>
    /// The mouse keeps a profile inside it (feature 0x8100). While that profile is in charge the mouse can refuse
    /// DPI and report rate changes: switching to host mode hands the control to the software.
    /// </summary>
    private static byte[]? WithHostMode(Channel ch, LogitechDevice device, Func<byte[]?> request, out string detail)
    {
        byte[]? answer = request();
        detail = answer is null && device.SoftwareMode == false
            ? "turn on Software mode first"
            : "error " + ch.LastError;
        return answer;
    }

    /// <summary>0 = wired (direct), 1 = gaming wireless (through the receiver).</summary>
    private static byte ConnectionType(LogitechDevice device) => device.Index == 0xFF ? (byte)0 : (byte)1;

    /// <summary>Sets the DPI of the first sensor. Returns the value the mouse reports afterwards.</summary>
    public static Task<(int? Dpi, string? Error)> SetDpiAsync(LogitechDevice device, int dpi) => Task.Run(() =>
    {
        bool extended = device.Features.TryGetValue(ExtendedAdjustableDpi, out byte feature);
        if (!extended && !device.Features.TryGetValue(AdjustableDpi, out feature))
        {
            return ((int?)null, "This device has no adjustable DPI.");
        }

        if (!extended && (dpi < device.DpiMin || dpi > device.DpiMax))
        {
            return (null, "The DPI must be between " + device.DpiMin + " and " + device.DpiMax + ".");
        }

        using Channel? ch = Channel.Open(device.Channel);
        if (ch is null)
        {
            return (null, "The device could not be opened. Close Logitech G HUB or Options+ and try again.");
        }

        byte[]? set = WithHostMode(ch, device, () => extended
            ? ch.Request(device.Index, feature, 6, new[]
            {
                (byte)0, (byte)(dpi >> 8), (byte)(dpi & 0xFF), (byte)(dpi >> 8), (byte)(dpi & 0xFF), device.DpiLod ?? (byte)2,
            })
            : ch.Request(device.Index, feature, 3, new[] { (byte)0, (byte)(dpi >> 8), (byte)(dpi & 0xFF) }), out string detail);
        if (set is null)
        {
            return (null, "The mouse did not accept the value (" + detail + ").");
        }

        byte[]? now = extended
            ? ch.Request(device.Index, feature, 5, new byte[] { 0 })
            : ch.Request(device.Index, feature, 2, new byte[] { 0 });
        int? actual = now is null ? null : (now[5] << 8) | now[6];
        device.Dpi = actual ?? dpi;
        if (actual is int shown && shown != dpi)
        {
            return (device.Dpi, "The mouse kept " + shown + " DPI: it is using the profile saved inside it.");
        }

        return (device.Dpi, null);
    });

    /// <summary>Sets the report (polling) rate. Returns an error message, or null.</summary>
    public static Task<string?> SetReportRateAsync(LogitechDevice device, int hz) => Task.Run(() =>
    {
        if (hz <= 0)
        {
            return (string?)"Choose a report rate.";
        }

        using Channel? ch = Channel.Open(device.Channel);
        if (ch is null)
        {
            return "The device could not be opened. Close Logitech G HUB or Options+ and try again.";
        }

        if (device.Features.TryGetValue(ExtendedReportRate, out byte extended))
        {
            int value = Array.IndexOf(ExtendedRatesHz, hz);
            if (value < 0)
            {
                return "This rate is not supported.";
            }

            if (WithHostMode(ch, device, () => ch.Request(device.Index, extended, 3, new[] { (byte)value, (byte)0, (byte)0 }), out string detail) is null)
            {
                return "The mouse did not accept the value (" + detail + ").";
            }

            byte[]? now = ch.Request(device.Index, extended, 2, new[] { ConnectionType(device), (byte)0, (byte)0 });
            if (now is not null && now[4] < ExtendedRatesHz.Length)
            {
                device.ReportRateHz = ExtendedRatesHz[now[4]];
                if (device.ReportRateHz != hz)
                {
                    return "The mouse kept " + device.ReportRateHz + " Hz: it is using the profile saved inside it.";
                }
            }
            else
            {
                device.ReportRateHz = hz;
            }

            return null;
        }

        if (!device.Features.TryGetValue(ReportRate, out byte feature))
        {
            return "This device has no adjustable report rate.";
        }

        byte interval = (byte)(1000 / hz);

        byte[]? set = ch.Request(device.Index, feature, 2, new[] { interval });
        if (set is null)
        {
            return "The mouse did not accept the value.";
        }

        device.ReportRateHz = hz;
        return null;
    });

    /// <summary>An open HID++ channel: sends a request and waits for the matching answer.</summary>
    private sealed class Channel : IDisposable
    {
        private readonly HidStream _stream;

        private Channel(HidStream stream)
        {
            _stream = stream;
            _stream.ReadTimeout = 400;
            _stream.WriteTimeout = 400;
        }

        public static Channel? Open(HidDevice device)
        {
            try
            {
                return device.TryOpen(out HidStream? stream) && stream is not null ? new Channel(stream) : null;
            }
            catch
            {
                return null;
            }
        }

        public void Dispose() => _stream.Dispose();

        /// <summary>HID++ error code of the last request (0 = none, -1 = no answer).</summary>
        public int LastError { get; private set; }

        /// <summary>The 20-byte answer, or null if there is none or the device answered with an error.</summary>
        public byte[]? Request(byte index, byte feature, int function, byte[]? parameters = null)
        {
            LastError = -1;
            try
            {
                var request = new byte[20];
                request[0] = 0x11;
                request[1] = index;
                request[2] = feature;
                request[3] = (byte)((function << 4) | SoftwareId);
                if (parameters is not null)
                {
                    Array.Copy(parameters, 0, request, 4, Math.Min(parameters.Length, 16));
                }

                _stream.Write(request);

                DateTime deadline = DateTime.UtcNow.AddMilliseconds(900);
                while (DateTime.UtcNow < deadline)
                {
                    byte[] answer = _stream.Read();
                    if (answer.Length < 7 || answer[0] != 0x11 || answer[1] != index)
                    {
                        continue;
                    }

                    // Error answer: feature index 0xFF (HID++ 2.0) or 0x8F (HID++ 1.0).
                    if (answer[2] is 0xFF or 0x8F)
                    {
                        LastError = answer[5];
                        return null;
                    }

                    if (answer[2] == feature && answer[3] == request[3])
                    {
                        LastError = 0;
                        return answer;
                    }
                }
            }
            catch (TimeoutException)
            {
                // No answer: the index has no device.
            }
            catch
            {
                // Read or write error: treated as no answer.
            }

            return null;
        }
    }
}
