using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace WinTune.Core;

/// <summary>
/// Software mode for the mouse buttons: while WinTune runs, a low-level mouse hook replaces the right, middle,
/// back and forward buttons with the action chosen for them (same 4-byte format as in the mouse profile).
/// The left button is never touched. Events sent by WinTune itself are ignored by the hook.
/// </summary>
public static class MouseButtonService
{
    private const int WhMouseLl = 14;
    private const int WmQuit = 0x0012;
    private const int WmRButtonDown = 0x0204;
    private const int WmRButtonUp = 0x0205;
    private const int WmMButtonDown = 0x0207;
    private const int WmMButtonUp = 0x0208;
    private const int WmXButtonDown = 0x020B;
    private const int WmXButtonUp = 0x020C;
    private const uint LlmhfInjected = 0x01;
    private const uint InputMouse = 0;
    private const uint InputKeyboard = 1;
    private const uint KeyUp = 0x0002;
    private const uint KeyExtended = 0x0001;

    private static readonly object Gate = new();
    private static readonly HookProc Proc = HookCallback;
    private static readonly HashSet<int> Pressed = new();

    private static Thread? _thread;
    private static uint _threadId;
    private static IntPtr _hook;

    // Action of each button (0 = left ... 4 = forward). null: the button keeps its normal function.
    private static volatile byte[]?[] _actions = new byte[]?[5];

    // Macro bound to each button ("M:" + id), looked up when the button is pressed so edits apply at once.
    private static volatile string?[] _macros = new string?[5];

    // Running macros and "held" state per slot: 0-4 the mouse buttons, KeySlot + virtual key the keyboard keys.
    private static readonly Dictionary<int, CancellationTokenSource> Running = new();
    private static readonly Dictionary<int, bool> Held = new();

    /// <summary>First slot of the keyboard keys (slot = KeySlot + virtual key).</summary>
    public const int KeySlot = 1000;

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    /// <summary>Applies the software profile in use (chosen by <see cref="MouseProfileService"/>).</summary>
    public static void ApplyFromSettings() => _ = MouseProfileService.RefreshAsync();

    public static byte[]? DecodeHex(string? hex)
    {
        if (string.IsNullOrEmpty(hex) || hex.Length != 8)
        {
            return null;
        }

        try
        {
            return Convert.FromHexString(hex);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public static string EncodeHex(byte[]? action) => action is null ? "" : Convert.ToHexString(action);

    /// <summary>
    /// Applies the bindings of a software profile: 8 hex digits (an action) or "M:" + id (a macro) per button.
    /// Actions that equal the normal function of the button are dropped: the button is left alone.
    /// </summary>
    public static void ApplyBindings(string?[]? bindings)
    {
        var clean = new byte[]?[5];
        var macros = new string?[5];
        if (bindings is not null)
        {
            for (int i = 1; i < 5 && i < bindings.Length; i++)
            {
                string? b = bindings[i];
                if (b is not null && b.StartsWith(LogitechButtons.MacroPrefix, StringComparison.Ordinal))
                {
                    macros[i] = b;
                    continue;
                }

                byte[]? a = DecodeHex(b);
                bool isDefault = a is not null && a.SequenceEqual(LogitechButtons.Default(i));
                clean[i] = a is null || isDefault ? null : a;
            }
        }

        _actions = clean;
        _macros = macros;
        for (int i = 0; i < 5; i++)
        {
            if (macros[i] is null)
            {
                StopMacro(i);
            }
        }

        if (clean.Any(a => a is not null) || macros.Any(m => m is not null))
        {
            Start();
        }
        else
        {
            Stop();
        }
    }

    private static void Start()
    {
        lock (Gate)
        {
            if (_thread is not null)
            {
                return;
            }

            var ready = new ManualResetEventSlim(false);
            _thread = new Thread(() => Run(ready)) { IsBackground = true, Name = "WinTune mouse buttons" };
            _thread.Start();
            ready.Wait(3000);
        }
    }

    private static void Stop()
    {
        lock (Gate)
        {
            if (_thread is null)
            {
                return;
            }

            PostThreadMessage(_threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
            _thread.Join(2000);
            _thread = null;
            lock (Pressed)
            {
                Pressed.RemoveWhere(slot => slot < KeySlot);
            }
        }
    }

    private static void Run(ManualResetEventSlim ready)
    {
        _threadId = GetCurrentThreadId();
        _hook = SetWindowsHookEx(WhMouseLl, Proc, GetModuleHandle(null), 0);
        ready.Set();
        if (_hook == IntPtr.Zero)
        {
            return;
        }

        while (GetMessage(out Msg msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }

        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }

    private static IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0)
            {
                int message = (int)wParam;
                int index = -1;
                bool down = false;
                var m = Marshal.PtrToStructure<MsLlHookStruct>(lParam);
                if ((m.Flags & LlmhfInjected) == 0)
                {
                    switch (message)
                    {
                        case WmRButtonDown: index = 1; down = true; break;
                        case WmRButtonUp: index = 1; break;
                        case WmMButtonDown: index = 2; down = true; break;
                        case WmMButtonUp: index = 2; break;
                        case WmXButtonDown: index = ((m.MouseData >> 16) & 0xFFFF) == 1 ? 3 : 4; down = true; break;
                        case WmXButtonUp: index = ((m.MouseData >> 16) & 0xFFFF) == 1 ? 3 : 4; break;
                    }

                    if (index > 0 && _macros[index] is string binding)
                    {
                        MouseMacro? macro = LogitechButtons.FindMacro(binding);
                        if (macro is not null)
                        {
                            Macro(index, macro, down);
                            return (IntPtr)1;
                        }
                    }

                    byte[]? action = index > 0 ? _actions[index] : null;
                    if (action is not null && Perform(index, action, down))
                    {
                        return (IntPtr)1;
                    }
                }
            }
        }
        catch
        {
            // A mouse hook must never throw: the event goes through untouched.
        }

        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    /// <summary>Does the action of a button. True if the original event must be swallowed.</summary>
    private static bool Perform(int index, byte[] a, bool down)
    {
        if (a.All(b => b == 0xFF))
        {
            return true;
        }

        if (a[0] == 0x80 && a[1] == 0x01)
        {
            int target = Array.FindIndex(new[] { 1, 2, 4, 8, 16 }, mask => mask == a[3]);
            if (target < 0 || target == index)
            {
                return false;
            }

            SendMouseButton(target, down);
            return true;
        }

        if (a[0] == 0x80 && a[1] == 0x02)
        {
            SendShortcut(a[2], a[3], down, index);
            return true;
        }

        if (a[0] == 0x80 && a[1] == 0x03)
        {
            int vk = MediaVk((a[2] << 8) | a[3]);
            if (vk != 0)
            {
                SendKey((ushort)vk, down, false);
            }

            return true;
        }

        if (a[0] == 0x90)
        {
            if (down)
            {
                byte code = a[1];
                _ = System.Threading.Tasks.Task.Run(() => LogitechService.HandleSpecialAsync(code));
            }

            return true;
        }

        // Macros are not available yet in software mode: the button does nothing.
        return a[0] == 0x00;
    }

    // ---- Macros ------------------------------------------------------------------------------------------------

    /// <summary>Starts or stops the macro of a button following its mode (once, while held, toggle, hold).</summary>
    private static void Macro(int index, MouseMacro macro, bool down)
    {
        lock (Running)
        {
            Held[index] = down;
            Running.TryGetValue(index, out CancellationTokenSource? current);
            bool running = current is not null;
            switch (macro.Mode)
            {
                case "Hold":
                    // Plays the steps once on press; the keys and buttons they hold down stay down until the button is released.
                    if (down && !running)
                    {
                        Launch(index, macro, repeat: false, whileHeld: false, holdUntilRelease: true);
                    }
                    else if (!down && running)
                    {
                        current!.Cancel();
                    }

                    break;
                case "WhileHeld":
                    if (down && !running)
                    {
                        Launch(index, macro, repeat: true, whileHeld: true);
                    }

                    break;
                case "Toggle":
                    if (down)
                    {
                        if (running)
                        {
                            current!.Cancel();
                        }
                        else
                        {
                            Launch(index, macro, repeat: true, whileHeld: false);
                        }
                    }

                    break;
                default:
                    if (down && !running)
                    {
                        Launch(index, macro, repeat: false, whileHeld: false);
                    }

                    break;
            }
        }
    }

    private static void Launch(int index, MouseMacro macro, bool repeat, bool whileHeld, bool holdUntilRelease = false)
    {
        var cts = new CancellationTokenSource();
        Running[index] = cts;
        List<MacroStep> steps = macro.Steps.ToList();
        var thread = new Thread(() =>
        {
            try
            {
                do
                {
                    PlaySteps(steps, cts.Token, holdUntilRelease);
                    if (!holdUntilRelease && steps.All(s => s.Kind != "Delay"))
                    {
                        // Without any pause a repeating macro would flood the system.
                        cts.Token.WaitHandle.WaitOne(30);
                    }
                }
                while (repeat && !cts.IsCancellationRequested && (!whileHeld || IsHeld(index)));
            }
            catch
            {
                // A failed step stops the macro.
            }
            finally
            {
                lock (Running)
                {
                    if (Running.TryGetValue(index, out CancellationTokenSource? now) && now == cts)
                    {
                        Running.Remove(index);
                    }
                }

                cts.Dispose();
            }
        })
        { IsBackground = true, Name = "WinTune macro" };
        thread.Start();
    }

    private static bool IsHeld(int index)
    {
        lock (Running)
        {
            return Held.TryGetValue(index, out bool held) && held;
        }
    }

    private static void StopMacro(int index)
    {
        lock (Running)
        {
            if (Running.TryGetValue(index, out CancellationTokenSource? cts))
            {
                cts.Cancel();
            }
        }
    }

    /// <summary>Stops the macros started by keyboard keys (the remapping changed or was turned off).</summary>
    public static void StopKeyMacros()
    {
        lock (Running)
        {
            foreach (KeyValuePair<int, CancellationTokenSource> entry in Running.Where(e => e.Key >= KeySlot))
            {
                entry.Value.Cancel();
            }
        }

        lock (Pressed)
        {
            Pressed.RemoveWhere(slot => slot >= KeySlot);
        }
    }

    /// <summary>
    /// Runs the binding of a keyboard key (8 hex digits or "M:" + macro id) for a press or a release.
    /// True if the original key event must be swallowed.
    /// </summary>
    public static bool RunKeyBinding(int vk, string binding, bool down)
    {
        int slot = KeySlot + vk;
        if (binding.StartsWith(LogitechButtons.MacroPrefix, StringComparison.Ordinal))
        {
            if (LogitechButtons.FindMacro(binding) is not MouseMacro macro)
            {
                // Deleted macro: the key keeps its normal function.
                return false;
            }

            Macro(slot, macro, down);
            return true;
        }

        return DecodeHex(binding) is byte[] action && Perform(slot, action, down);
    }

    /// <summary>
    /// Plays the steps once. Keys and buttons still held at the end are released;
    /// with <paramref name="holdUntilCancel"/> they are released only when the macro is stopped (button released).
    /// </summary>
    public static void PlaySteps(IReadOnlyList<MacroStep> steps, CancellationToken token, bool holdUntilCancel = false)
    {
        var keysDown = new List<byte>();
        var buttonsDown = new List<int>();
        try
        {
            foreach (MacroStep step in steps)
            {
                if (token.IsCancellationRequested)
                {
                    break;
                }

                switch (step.Kind)
                {
                    case "Press":
                        HidKey(step.Key, true);
                        token.WaitHandle.WaitOne(10);
                        HidKey(step.Key, false);
                        break;
                    case "Down":
                        HidKey(step.Key, true);
                        keysDown.Add(step.Key);
                        break;
                    case "Up":
                        HidKey(step.Key, false);
                        keysDown.Remove(step.Key);
                        break;
                    case "Delay":
                        token.WaitHandle.WaitOne(Math.Clamp(step.Ms, 0, 600000));
                        break;
                    case "Text":
                        SendText(step.Text);
                        break;
                    case "Click":
                        SendMouseButton(step.Button, true);
                        token.WaitHandle.WaitOne(10);
                        SendMouseButton(step.Button, false);
                        break;
                    case "MouseDown":
                        SendMouseButton(step.Button, true);
                        buttonsDown.Add(step.Button);
                        break;
                    case "MouseUp":
                        SendMouseButton(step.Button, false);
                        buttonsDown.Remove(step.Button);
                        break;
                }
            }

            if (holdUntilCancel && !token.IsCancellationRequested)
            {
                token.WaitHandle.WaitOne();
            }
        }
        finally
        {
            foreach (byte key in keysDown)
            {
                HidKey(key, false);
            }

            foreach (int button in buttonsDown)
            {
                SendMouseButton(button, false);
            }
        }
    }

    private static void HidKey(byte hid, bool down)
    {
        int vk = HidToVk(hid, out bool extended);
        if (vk != 0)
        {
            SendKey((ushort)vk, down, extended);
        }
    }

    private static void SendText(string text)
    {
        foreach (char c in text)
        {
            var input = new Input[2];
            input[0].Type = InputKeyboard;
            input[0].Union.Ki = new KeybdInput { Scan = c, Flags = 0x0004 };
            input[1].Type = InputKeyboard;
            input[1].Union.Ki = new KeybdInput { Scan = c, Flags = 0x0004 | KeyUp };
            SendInput(2, input, Marshal.SizeOf<Input>());
        }
    }

    /// <summary>USB keyboard code of a Windows virtual-key (0 if there is none).</summary>
    public static byte VkToHid(int vk)
    {
        for (int hid = 1; hid < 256; hid++)
        {
            if (HidToVk((byte)hid, out _) == vk)
            {
                return (byte)hid;
            }
        }

        return 0;
    }

    private static void SendShortcut(byte modifiers, byte hidKey, bool down, int index)
    {
        ushort[] mods = new[]
        {
            (modifiers & 1) != 0 ? (ushort)0x11 : (ushort)0,
            (modifiers & 2) != 0 ? (ushort)0x10 : (ushort)0,
            (modifiers & 4) != 0 ? (ushort)0x12 : (ushort)0,
            (modifiers & 8) != 0 ? (ushort)0x5B : (ushort)0,
        }.Where(v => v != 0).ToArray();

        int vk = HidToVk(hidKey, out bool extended);
        if (down)
        {
            bool first;
            lock (Pressed)
            {
                first = Pressed.Add(index);
            }

            if (!first)
            {
                // A keyboard key held down repeats: the main key repeats too, the modifiers stay held.
                if (vk != 0)
                {
                    SendKey((ushort)vk, true, extended);
                }

                return;
            }

            foreach (ushort mod in mods)
            {
                SendKey(mod, true, false);
            }

            if (vk != 0)
            {
                SendKey((ushort)vk, true, extended);
            }
        }
        else if (RemovePressed(index))
        {
            if (vk != 0)
            {
                SendKey((ushort)vk, false, extended);
            }

            foreach (ushort mod in mods.Reverse())
            {
                SendKey(mod, false, false);
            }
        }
    }

    private static bool RemovePressed(int index)
    {
        lock (Pressed)
        {
            return Pressed.Remove(index);
        }
    }

    private static void SendKey(ushort vk, bool down, bool extended)
    {
        var input = new Input[1];
        input[0].Type = InputKeyboard;
        input[0].Union.Ki = new KeybdInput { Vk = vk, Flags = (down ? 0u : KeyUp) | (extended ? KeyExtended : 0u) };
        SendInput(1, input, Marshal.SizeOf<Input>());
    }

    private static void SendMouseButton(int index, bool down)
    {
        // index: 0 left, 1 right, 2 middle, 3 back, 4 forward
        (uint flags, uint data) = index switch
        {
            0 => (down ? 0x0002u : 0x0004u, 0u),
            1 => (down ? 0x0008u : 0x0010u, 0u),
            2 => (down ? 0x0020u : 0x0040u, 0u),
            3 => (down ? 0x0080u : 0x0100u, 1u),
            _ => (down ? 0x0080u : 0x0100u, 2u),
        };

        var input = new Input[1];
        input[0].Type = InputMouse;
        input[0].Union.Mi = new MouseInput { Flags = flags, MouseData = data };
        SendInput(1, input, Marshal.SizeOf<Input>());
    }

    /// <summary>Windows virtual-key of a USB keyboard usage code (the code stored in the profile).</summary>
    public static int HidToVk(byte hid, out bool extended)
    {
        extended = false;
        switch (hid)
        {
            case 0xE0: return 0xA2;
            case 0xE1: return 0xA0;
            case 0xE2: return 0xA4;
            case 0xE5: return 0xA1;
        }

        if (hid is 0xE3 or 0xE4 or 0xE6 or 0xE7)
        {
            extended = true;
            return hid switch { 0xE3 => 0x5B, 0xE4 => 0xA3, 0xE6 => 0xA5, _ => 0x5C };
        }

        if (hid is >= 0x04 and <= 0x1D)
        {
            return 'A' + (hid - 0x04);
        }

        if (hid is >= 0x1E and <= 0x26)
        {
            return '1' + (hid - 0x1E);
        }

        if (hid == 0x27)
        {
            return '0';
        }

        if (hid is >= 0x3A and <= 0x45)
        {
            return 0x70 + (hid - 0x3A);
        }

        if (hid is >= 0x68 and <= 0x73)
        {
            return 0x7C + (hid - 0x68);
        }

        switch (hid)
        {
            case 0x28: return 0x0D;
            case 0x29: return 0x1B;
            case 0x2A: return 0x08;
            case 0x2B: return 0x09;
            case 0x2C: return 0x20;
            case 0x2D: return 0xBD;
            case 0x2E: return 0xBB;
            case 0x2F: return 0xDB;
            case 0x30: return 0xDD;
            case 0x31: return 0xDC;
            case 0x33: return 0xBA;
            case 0x34: return 0xDE;
            case 0x35: return 0xC0;
            case 0x36: return 0xBC;
            case 0x37: return 0xBE;
            case 0x38: return 0xBF;
            case 0x39: return 0x14;
            case 0x46: return 0x2C;
            case 0x47: return 0x91;
            case 0x48: return 0x13;
            case 0x53: return 0x90;
            case 0x55: return 0x6A;
            case 0x56: return 0x6D;
            case 0x57: return 0x6B;
            case 0x62: return 0x60;
            case 0x63: return 0x6E;
        }

        if (hid is >= 0x59 and <= 0x61)
        {
            return 0x61 + (hid - 0x59);
        }

        extended = true;
        return hid switch
        {
            0x49 => 0x2D,
            0x4A => 0x24,
            0x4B => 0x21,
            0x4C => 0x2E,
            0x4D => 0x23,
            0x4E => 0x22,
            0x4F => 0x27,
            0x50 => 0x25,
            0x51 => 0x28,
            0x52 => 0x26,
            0x54 => 0x6F,
            0x65 => 0x5D,
            _ => 0,
        };
    }

    private static int MediaVk(int usage) => usage switch
    {
        0x00CD => 0xB3,
        0x00B5 => 0xB0,
        0x00B6 => 0xB1,
        0x00B7 => 0xB2,
        0x00E2 => 0xAD,
        0x00E9 => 0xAF,
        0x00EA => 0xAE,
        0x0192 => 0xB7,
        0x018A => 0xB4,
        0x0194 => 0xB6,
        0x0223 => 0xAC,
        0x0224 => 0xA6,
        0x0225 => 0xA7,
        0x0227 => 0xA8,
        0x0221 => 0xAA,
        _ => 0,
    };

    // ---------- Native ----------

    [StructLayout(LayoutKind.Sequential)]
    private struct MsLlHookStruct
    {
        public int X;
        public int Y;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public IntPtr Hwnd;
        public uint Message;
        public IntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Union;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public MouseInput Mi;

        [FieldOffset(0)]
        public KeybdInput Ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int Dx;
        public int Dy;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeybdInput
    {
        public ushort Vk;
        public ushort Scan;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out Msg msg, IntPtr hWnd, uint min, uint max);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref Msg msg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref Msg msg);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostThreadMessage(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, Input[] pInputs, int cbSize);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
