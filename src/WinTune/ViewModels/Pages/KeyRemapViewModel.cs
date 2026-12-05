using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using WinTune.Core;

namespace WinTune.ViewModels;

/// <summary>One key of the drawn keyboard.</summary>
public sealed class RemapKeyViewModel : ObservableObject
{
    // One key unit in pixels (key + gap), as on a real keyboard.
    private const double Unit = 43;

    private string? _binding;
    private bool _isSelected;
    private bool _isReserved;

    public RemapKeyViewModel(string name, byte code, double units, double gapBefore, double gapAfter = 3)
    {
        Name = name;
        Code = code;
        Width = units * Unit - 3;
        Margin = new Thickness(gapBefore * Unit, 0, 3, gapAfter);
    }

    public string Name { get; }

    /// <summary>USB keyboard code of the key.</summary>
    public byte Code { get; }

    public double Width { get; }

    public Thickness Margin { get; }

    public string? Binding
    {
        get => _binding;
        set
        {
            _binding = value;
            Raise();
            Raise(nameof(IsRemapped));
            Raise(nameof(RemapLabel));
            Raise(nameof(RemapVisibility));
            Raise(nameof(ToolTip));
        }
    }

    public bool IsRemapped => _binding is not null;

    /// <summary>New action written under the key name, in brackets: "(I)", "(Ctrl+C)", "(Volume up)".</summary>
    public string RemapLabel => _binding is null ? "" : "(" + KeyRemapViewModel.ShortBinding(_binding) + ")";

    public Visibility RemapVisibility => _binding is null ? Visibility.Collapsed : Visibility.Visible;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            _isSelected = value;
            Raise();
            Raise(nameof(Appearance));
        }
    }

    /// <summary>The key is the trigger of the accented letters: it cannot be remapped.</summary>
    public bool IsReserved
    {
        get => _isReserved;
        set
        {
            _isReserved = value;
            Raise();
            Raise(nameof(IsEnabled));
            Raise(nameof(ToolTip));
        }
    }

    public bool IsEnabled => !_isReserved;

    public Wpf.Ui.Controls.ControlAppearance Appearance =>
        _isSelected ? Wpf.Ui.Controls.ControlAppearance.Primary : Wpf.Ui.Controls.ControlAppearance.Secondary;

    public string ToolTip => _isReserved
        ? Name + ": trigger of the accented letters (change it in the Accented letters tab)"
        : _binding is null ? Name : Name + " → " + KeyRemapViewModel.DescribeBinding(_binding);
}

/// <summary>A remapped key in the list under the drawing.</summary>
public sealed record RemappedKeyRow(byte Code, string Key, string Action, string Note);

/// <summary>
/// Key remapping of the Keyboard page: the drawn keyboard, the editor of the selected key, the remapped keys
/// and the keyboard profiles (separate from the mouse ones). The accented letters always come first.
/// </summary>
public sealed partial class KeyRemapViewModel : ObservableObject
{
    private readonly Dictionary<byte, RemapKeyViewModel> _keys = new();

    private string _editingName = "Default";
    private string _profileNameText = "Default";
    private byte _selected;
    private byte[]? _pending;
    private string? _pendingMacro;
    private byte _pendingKey;
    private bool _ctrl;
    private bool _shift;
    private bool _alt;
    private bool _win;
    private string _pendingText = "";
    private string _status = "";
    private bool _detecting;
    private List<string> _runningApps = new();
    private string _selectedRunningApp = "";

    public KeyRemapViewModel()
    {
        Rows = BuildLayout();
        foreach (RemapKeyViewModel key in Rows.SelectMany(r => r))
        {
            _keys[key.Code] = key;
        }
    }

    public static KeyboardSaved Saved => KeyboardProfileService.Saved;

    /// <summary>Rows of the drawn keyboard (US labels; a tenkeyless layout).</summary>
    public List<List<RemapKeyViewModel>> Rows { get; }

    /// <summary>Short text of an action, to fit under the key name in the drawing.</summary>
    public static string ShortBinding(string binding)
    {
        if (binding.StartsWith(LogitechButtons.MacroPrefix, StringComparison.Ordinal))
        {
            return LogitechButtons.FindMacro(binding)?.Name ?? "macro?";
        }

        string text = DescribeBinding(binding);
        foreach ((string longName, string shortName) in ShortNames)
        {
            text = text.Replace(longName, shortName, StringComparison.Ordinal);
        }

        return text;
    }

    private static readonly (string, string)[] ShortNames =
    {
        ("Left Ctrl", "LCtrl"), ("Right Ctrl", "RCtrl"), ("Left Shift", "LShift"), ("Right Shift", "RShift"),
        ("Left Alt", "LAlt"), ("Right Alt", "RAlt"), ("Left Windows", "LWin"), ("Right Windows", "RWin"),
        (" arrow", ""), ("Page up", "PgUp"), ("Page down", "PgDn"), ("Caps lock", "Caps"), ("Print screen", "PrtSc"),
    };

    public static string DescribeBinding(string binding) =>
        binding.StartsWith(LogitechButtons.MacroPrefix, StringComparison.Ordinal)
            ? (LogitechButtons.FindMacro(binding) is MouseMacro macro ? "Macro: " + macro.Name : "Macro (deleted)")
            : MouseButtonService.DecodeHex(binding) is byte[] action ? LogitechButtons.Describe(action) : "?";

    private static string Hex(byte code) => code.ToString("X2");

    // ---------- Loading ----------

    /// <summary>Reads the settings again (the page was opened, or something changed elsewhere).</summary>
    public void Load()
    {
        string select = Saved.Find(_editingName)?.Name ?? Saved.Default.Name;
        ReloadProfiles(select);
        RefreshReserved();
        RefreshActive();
        Raise(nameof(Enabled));
    }

    /// <summary>The trigger of the accented letters cannot be remapped: its key is disabled in the drawing.</summary>
    public void RefreshReserved()
    {
        byte reserved = ReservedCode;
        foreach (RemapKeyViewModel key in _keys.Values)
        {
            key.IsReserved = key.Code == reserved;
        }

        if (_selected != 0 && _selected == reserved)
        {
            Select(0);
        }

        RefreshList();
        RefreshSelected();
    }

    /// <summary>USB code of the accented-letters trigger, or 0 when that feature is off.</summary>
    private static byte ReservedCode => !AppSettings.Current.KeyboardEnabled
        ? (byte)0
        : AppSettings.Current.KeyboardTrigger == KeyboardService.RightCtrl ? (byte)0xE4 : (byte)0xE6;

    /// <summary>Warning when the accented-letters trigger is also remapped in some keyboard profile.</summary>
    public string? ReservedConflict()
    {
        byte reserved = ReservedCode;
        if (reserved == 0)
        {
            return null;
        }

        List<string> profiles = Saved.EnsureProfiles().Where(p => p.Keys.ContainsKey(Hex(reserved))).Select(p => p.Name).ToList();
        return profiles.Count == 0
            ? null
            : TriggerName + " is also remapped in the keyboard profile " + string.Join(", ", profiles.Select(n => "\"" + n + "\""))
                + ": while the accented letters are on, that remapping is not used.";
    }

    private static string TriggerName =>
        AppSettings.Current.KeyboardTrigger == KeyboardService.RightCtrl ? "Right Ctrl" : "Right Alt";

    public void RefreshMacros()
    {
        Raise(nameof(MacroItems));
        Raise(nameof(NoMacrosVisibility));
        foreach (RemapKeyViewModel key in _keys.Values)
        {
            key.Binding = key.Binding;
        }

        RefreshList();
        RefreshSelected();
    }

    // ---------- On/off and profile in use ----------

    /// <summary>Key remapping on: the keys of the profile in use do their new action.</summary>
    public bool Enabled
    {
        get => Saved.Enabled;
        set
        {
            if (value == Saved.Enabled)
            {
                return;
            }

            Saved.Enabled = value;
            SaveAndApply();
            Raise();
            Status = value ? "Key remapping is on." : "Key remapping is off: every key works normally. The accented letters are not affected.";
        }
    }

    public string ActiveText => KeyboardProfileService.ActiveProfile.Length == 0
        ? "Key remapping is off."
        : "In use now: " + KeyboardProfileService.ActiveProfile + " (" + KeyboardProfileService.ActiveReason + ").";

    public void RefreshActive()
    {
        Raise(nameof(ActiveText));
        Raise(nameof(EditingHint));
    }

    private void SaveAndApply()
    {
        AppSettings.Current.Save();
        KeyboardProfileService.Refresh();
        RefreshActive();
    }

    // ---------- Profiles ----------

    public KeyboardProfile Editing => Saved.Find(_editingName) ?? Saved.Default;

    public List<string> ProfileNames => Saved.EnsureProfiles().Select(p => p.Name).ToList();

    /// <summary>The profile shown in the drawing and in the editor.</summary>
    public string EditingName
    {
        get => _editingName;
        set
        {
            if (string.IsNullOrEmpty(value) || value == _editingName || Saved.Find(value) is null)
            {
                return;
            }

            _editingName = value;
            _profileNameText = value;
            Raise();
            Raise(nameof(ProfileNameText));
            ShowEditing();
        }
    }

    /// <summary>Text of the editable profile box (a new name for New or Rename).</summary>
    public string ProfileNameText { get => _profileNameText; set { _profileNameText = value ?? ""; Raise(); } }

    public bool CanDelete => !Editing.IsDefault;

    public ObservableCollection<string> EditingApps { get; } = new();

    public Visibility DefaultNoteVisibility => Editing.IsDefault ? Visibility.Visible : Visibility.Collapsed;

    public Visibility AppsVisibility => Editing.IsDefault ? Visibility.Collapsed : Visibility.Visible;

    public string EditingHint => "Changes to keys go into the profile \"" + Editing.Name + "\""
        + (Editing.Name == KeyboardProfileService.ActiveProfile ? ", which is in use now." : ". They apply when this profile is in use.");

    public List<string> RunningApps { get => _runningApps; private set { _runningApps = value; Raise(); } }

    public string SelectedRunningApp { get => _selectedRunningApp; set { _selectedRunningApp = value ?? ""; Raise(); } }

    public void RefreshRunningApps() => RunningApps = MouseProfileService.RunningWindowApps();

    private void ReloadProfiles(string select)
    {
        _editingName = select;
        _profileNameText = select;
        Raise(nameof(ProfileNames));
        Raise(nameof(EditingName));
        Raise(nameof(ProfileNameText));
        ShowEditing();
    }

    private void ShowEditing()
    {
        KeyboardProfile profile = Editing;
        foreach (RemapKeyViewModel key in _keys.Values)
        {
            key.Binding = profile.Keys.TryGetValue(Hex(key.Code), out string? binding) ? binding : null;
        }

        EditingApps.Clear();
        foreach (string app in profile.Apps)
        {
            EditingApps.Add(app);
        }

        Raise(nameof(CanDelete));
        Raise(nameof(DefaultNoteVisibility));
        Raise(nameof(AppsVisibility));
        Raise(nameof(EditingHint));
        RefreshList();
        RefreshSelected();
    }

    // ---------- Remapped keys of the profile ----------

    public List<RemappedKeyRow> Remapped { get; private set; } = new();

    public Visibility NoRemapsVisibility => Remapped.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void RefreshList()
    {
        byte reserved = ReservedCode;
        Remapped = Editing.Keys
            .Select(entry => byte.TryParse(entry.Key, System.Globalization.NumberStyles.HexNumber, null, out byte code)
                ? new RemappedKeyRow(
                    code,
                    LogitechButtons.KeyName(code),
                    DescribeBinding(entry.Value),
                    code == reserved ? "Not used: it is the trigger of the accented letters" : "")
                : null)
            .OfType<RemappedKeyRow>()
            .OrderBy(r => r.Key, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        Raise(nameof(Remapped));
        Raise(nameof(NoRemapsVisibility));
    }

    // ---------- Selected key and its editor ----------

    public Visibility EditorVisibility => _selected == 0 ? Visibility.Collapsed : Visibility.Visible;

    public string EditorTitle => _selected == 0 ? "" : "Key: " + LogitechButtons.KeyName(_selected);

    public string CurrentText => _selected == 0
        ? ""
        : Editing.Keys.TryGetValue(Hex(_selected), out string? binding)
            ? "Now: " + DescribeBinding(binding) + " (in the profile \"" + Editing.Name + "\")."
            : "Now: normal function.";

    /// <summary>Reminder that trigger + key still types the accented letter.</summary>
    public string AccentNote
    {
        get
        {
            if (_selected == 0 || !AppSettings.Current.KeyboardEnabled)
            {
                return "";
            }

            int vk = MouseButtonService.HidToVk(_selected, out _);
            KeyMapping? mapping = AppSettings.Current.KeyboardMappings
                .FirstOrDefault(m => m.Normal.Length > 0 && KeyboardService.ResolveVk(m.Key) == vk);
            return mapping is null
                ? ""
                : "With " + TriggerName + " held, this key still types " + mapping.Normal
                    + " (accented letters come first). The new action is used when the key is pressed on its own.";
        }
    }

    public Visibility AccentNoteVisibility => AccentNote.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    public string PendingText
    {
        get => _pendingText;
        private set
        {
            _pendingText = value;
            Raise();
            Raise(nameof(HasPending));
        }
    }

    /// <summary>An action has been chosen in the editor: the dialog can set it.</summary>
    public bool HasPending => _pending is not null || _pendingMacro is not null;

    /// <summary>Text at the top of the editor dialog: what the key does now, and the accented letter it keeps.</summary>
    public string EditorInfo => AccentNote.Length == 0 ? CurrentText : CurrentText + "\n" + AccentNote;


    public string MacroNote => "The macro mode (once, repeat while held, toggle, keep held) is set in the macro itself.";

    /// <summary>Raised when a key is chosen (drawing, list or Detect a key): the page opens the editor dialog.</summary>
    public event Action? EditRequested;

    /// <summary>The editor dialog was closed: no key is selected any more.</summary>
    public void EndEdit() => Select(0);

    public string Status { get => _status; private set { _status = value; Raise(); } }

    private void Select(byte code)
    {
        if (_selected != 0 && _keys.TryGetValue(_selected, out RemapKeyViewModel? old))
        {
            old.IsSelected = false;
        }

        _selected = code;
        if (code != 0 && _keys.TryGetValue(code, out RemapKeyViewModel? key))
        {
            key.IsSelected = true;
        }

        _pending = null;
        _pendingMacro = null;
        _pendingKey = 0;
        PendingText = code == 0 ? "" : "Choose the new action in one of the tabs.";
        RefreshSelected();
    }

    private void RefreshSelected()
    {
        Raise(nameof(EditorVisibility));
        Raise(nameof(EditorTitle));
        Raise(nameof(CurrentText));
        Raise(nameof(AccentNote));
        Raise(nameof(AccentNoteVisibility));
        Raise(nameof(EditorInfo));
    }

    // ---------- Choosing the action ----------

    public List<ActionItem> MouseItems => LogitechButtons.MouseItems;

    public List<ActionItem> SpecialItems => LogitechButtons.SpecialItems;

    public List<ActionItem> DisabledItems => LogitechButtons.DisabledItems;

    public List<ActionItem> MediaItems => LogitechButtons.MediaItems;

    public List<ActionItem> ShortcutItems => LogitechButtons.ShortcutItems;

    public List<KeyCap[]> KeyboardRows => LogitechButtons.KeyboardRows;

    public List<MouseMacro> MacroItems => AppSettings.Current.Macros.ToList();

    public Visibility NoMacrosVisibility => AppSettings.Current.Macros.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    public bool Ctrl { get => _ctrl; set { _ctrl = value; Raise(); RebuildKey(); } }

    public bool Shift { get => _shift; set { _shift = value; Raise(); RebuildKey(); } }

    public bool Alt { get => _alt; set { _alt = value; Raise(); RebuildKey(); } }

    public bool Win { get => _win; set { _win = value; Raise(); RebuildKey(); } }

    private void Choose(byte[] action, string? macro = null)
    {
        _pending = action;
        _pendingMacro = macro;
        PendingText = "New action: " + (macro is null ? LogitechButtons.Describe(action) : DescribeBinding(macro)) + ".";
    }

    private void RebuildKey()
    {
        if (_pendingKey == 0)
        {
            return;
        }

        byte mods = (byte)((_ctrl ? 1 : 0) | (_shift ? 2 : 0) | (_alt ? 4 : 0) | (_win ? 8 : 0));
        Choose(LogitechButtons.Key(mods, _pendingKey));
    }

    // ---------- Detecting the key to remap ----------

    /// <summary>True while WinTune waits for the key to remap (remapping paused, so the real key arrives).</summary>
    public bool IsDetecting
    {
        get => _detecting;
        private set
        {
            _detecting = value;
            KeyboardService.PauseRemaps(value);
            Raise();
            Raise(nameof(DetectText));
        }
    }

    public string DetectText => _detecting ? "Press the key to remap..." : "Detect a key";

    /// <summary>The key pressed while detecting (virtual key from the view).</summary>
    public void OnDetected(int vk)
    {
        IsDetecting = false;
        byte code = MouseButtonService.VkToHid(vk);
        if (code == 0)
        {
            Status = "This key cannot be remapped.";
            return;
        }

        if (code == ReservedCode)
        {
            Status = TriggerName + " is the trigger of the accented letters and cannot be remapped.";
            return;
        }

        Select(code);
        Status = "";
        EditRequested?.Invoke();
    }
}
