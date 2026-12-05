using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Linq;
using System.Windows;
using WinTune.Core;

namespace WinTune.ViewModels;

/// <summary>Card of a Logitech device on the Mouse page.</summary>
public sealed partial class LogitechRowViewModel : ObservableObject
{
    private string _dpiText = "";
    private string _selectedRate = "";
    private string _status = "";

    public LogitechRowViewModel(LogitechDevice device)
    {
        Device = device;
        _dpiText = device.Dpi?.ToString() ?? "";
        Rates = device.ReportRatesHz.OrderByDescending(r => r).Select(r => r + " Hz").ToList();
        _selectedRate = device.ReportRateHz is int hz ? hz + " Hz" : "";
        SelectCurrentProfile();
        _editingName = Saved.Find(MouseProfileService.ActiveProfile)?.Name ?? Saved.Default.Name;
    }

    public LogitechDevice Device { get; }

    public string Name => Device.Name;

    public string Summary
    {
        get
        {
            var parts = new List<string>();
            if (Device.BatteryPercent is int battery)
            {
                parts.Add("Battery " + battery + "%" + (Device.BatteryState.Length > 0 ? " (" + Device.BatteryState + ")" : ""));
            }

            parts.Add("HID++ " + Device.Protocol);
            return string.Join("  ·  ", parts);
        }
    }

    /// <summary>Profiles saved in the mouse that can receive the values (only if the mouse has several).</summary>
    public List<LogitechProfile> Profiles => Device.Profiles;

    public Visibility ProfileVisibility => Device.HasProfiles ? Visibility.Visible : Visibility.Collapsed;

    public bool HasProfileList => Device.Profiles.Count > 0;

    public string ProfileNote => Device.Profiles.Count > 0
        ? ""
        : "The profiles saved in the mouse could not be read (see Technical details), so nothing can be saved there.";

    public Visibility ProfileNoteVisibility => Device.Profiles.Count > 0 ? Visibility.Collapsed : Visibility.Visible;

    public Visibility ProfilePickerVisibility => Device.Profiles.Count > 1 ? Visibility.Visible : Visibility.Collapsed;

    private LogitechProfile? _selectedProfile;

    /// <summary>Profile saved in the mouse that is shown and changed. Choosing another one reads its buttons.</summary>
    public LogitechProfile? SelectedProfile
    {
        get => _selectedProfile;
        set
        {
            if (value == _selectedProfile)
            {
                return;
            }

            _selectedProfile = value;
            Raise();
            if (value is not null)
            {
                _ = LoadButtonsAsync();
            }
        }
    }

    public void SelectCurrentProfile()
    {
        // The field is set directly: the callers read the buttons themselves.
        _selectedProfile = Device.Profiles.FirstOrDefault(p => p.Sector == Device.CurrentSector) ?? Device.Profiles.FirstOrDefault();
        Raise(nameof(SelectedProfile));
    }

    // ---- Buttons of the profile --------------------------------------------------------------------------------

    private readonly string[] _buttonTexts = { "", "", "", "", "" };
    private int _editIndex = -1;
    private byte[]? _pending;
    private byte _pendingKey;
    private string _pendingText = "";
    private bool _ctrl;
    private bool _shift;
    private bool _alt;
    private bool _win;
    private string _buttonStatus = "";

    public byte[][]? ButtonActions { get; private set; }

    public Visibility ButtonsVisibility => Device.Profiles.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    public string Button0 => _buttonTexts[0];

    public string Button1 => _buttonTexts[1];

    public string Button2 => _buttonTexts[2];

    public string Button3 => _buttonTexts[3];

    public string Button4 => _buttonTexts[4];

    public List<ActionItem> MouseItems => LogitechButtons.MouseItems;

    public List<ActionItem> SpecialItems => LogitechButtons.SpecialItems;

    public List<ActionItem> DisabledItems => LogitechButtons.DisabledItems;

    public List<ActionItem> MediaItems => LogitechButtons.MediaItems;

    public List<ActionItem> ShortcutItems => LogitechButtons.ShortcutItems;

    public List<KeyCap[]> KeyboardRows => LogitechButtons.KeyboardRows;

    public int EditIndex => _editIndex;

    public Visibility EditorVisibility => _editIndex >= 0 ? Visibility.Visible : Visibility.Collapsed;

    public string EditorTitle => _editIndex >= 0 ? "Button: " + LogitechButtons.ButtonNames[_editIndex] : "";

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

    /// <summary>An action has been chosen in the editor: the dialog can write it.</summary>
    public bool HasPending => _pending is not null || PendingMacroId is not null;

    /// <summary>Text at the top of the editor dialog: what the button does now and where the change goes.</summary>
    public string EditorInfo => _editIndex < 0 ? "" : "Now: " + _buttonTexts[_editIndex] + ".\n" + ButtonsModeText;


    public string MacroNote => "In software mode every step works. In the mouse memory (Software mode off, or Save to onboard profile) a macro can hold only keys and pauses, and plays once.";

    /// <summary>Raised when a button of the drawing is clicked: the page opens the editor dialog.</summary>
    public static event Action<LogitechRowViewModel>? ButtonEditRequested;

    /// <summary>The editor dialog was closed.</summary>
    public void EndEdit()
    {
        _editIndex = -1;
        _pending = null;
        _pendingKey = 0;
        PendingMacroId = null;
        Raise(nameof(EditIndex));
        Raise(nameof(EditorVisibility));
        Raise(nameof(EditorTitle));
    }

    private void RequestEdit() => ButtonEditRequested?.Invoke(this);

    public bool Ctrl { get => _ctrl; set { _ctrl = value; Raise(); RebuildKey(); } }

    public bool Shift { get => _shift; set { _shift = value; Raise(); RebuildKey(); } }

    public bool Alt { get => _alt; set { _alt = value; Raise(); RebuildKey(); } }

    public bool Win { get => _win; set { _win = value; Raise(); RebuildKey(); } }

    public string ButtonStatus
    {
        get => _buttonStatus;
        set
        {
            _buttonStatus = value;
            Raise();
        }
    }

    /// <summary>Reads the actions of the buttons from the selected profile.</summary>
    public async Task LoadButtonsAsync()
    {
        if (SelectedProfile is null)
        {
            return;
        }

        (byte[][]? actions, string? error) = await LogitechService.ReadButtonsAsync(Device, SelectedProfile);
        if (actions is null)
        {
            ButtonStatus = error ?? "The buttons could not be read.";
            return;
        }

        ButtonActions = actions;
        RefreshButtonTexts();
    }

    /// <summary>Buttons of the software profile being edited (null: normal function).</summary>
    public byte[]?[] SoftwareActions() => Editing.Buttons.Select(MouseButtonService.DecodeHex).ToArray();

    // ---- Software profiles ---------------------------------------------------------------------------------------

    private string _editingName = "";
    private string _profileNameText = "";
    private string _selectedRunningApp = "";
    private List<string> _runningApps = new();

    public MouseSaved Saved => MouseProfileService.GetSaved(Name);

    public List<string> SoftProfileNames => Saved.EnsureProfiles().Select(p => p.Name).ToList();

    /// <summary>The software profile shown and changed on the page.</summary>
    public SoftwareProfile Editing => Saved.Find(_editingName) ?? Saved.Default;

    public string EditingName
    {
        get => _editingName;
        set
        {
            if (value is null || value == _editingName)
            {
                return;
            }

            _editingName = value;
            Raise();
            ShowEditing();
        }
    }

    public string ProfileNameText
    {
        get => _profileNameText;
        set
        {
            _profileNameText = value ?? "";
            Raise();
        }
    }

    public List<string> EditingApps => Editing.Apps.ToList();

    public Visibility AppsVisibility => Editing.IsDefault ? Visibility.Collapsed : Visibility.Visible;

    public Visibility DefaultNoteVisibility => Editing.IsDefault ? Visibility.Visible : Visibility.Collapsed;

    public bool CanDelete => !Editing.IsDefault;

    public List<string> RunningApps
    {
        get => _runningApps;
        set
        {
            _runningApps = value;
            Raise();
        }
    }

    public string SelectedRunningApp
    {
        get => _selectedRunningApp;
        set
        {
            _selectedRunningApp = value ?? "";
            Raise();
        }
    }

    public string ActiveText => MouseProfileService.ActiveProfile.Length == 0
        ? ""
        : "In use now: " + MouseProfileService.ActiveProfile + " (" + MouseProfileService.ActiveReason + ").";

    public string EditingHint => "DPI, report rate and buttons below are saved in the software profile \"" + Editing.Name + "\""
        + (Editing.Name == MouseProfileService.ActiveProfile ? ", which is in use now." : ". They are used when this profile is in use.");

    public bool IsEditingActive => Editing.Name == MouseProfileService.ActiveProfile;

    /// <summary>Reloads the list of profiles and selects one (the active one if none is given).</summary>
    public void ReloadProfiles(string? select = null)
    {
        Raise(nameof(SoftProfileNames));
        string name = select ?? (Saved.Find(MouseProfileService.ActiveProfile)?.Name ?? Saved.Default.Name);
        _editingName = "";
        EditingName = name;
    }

    /// <summary>Shows the values of the profile being edited.</summary>
    public void ShowEditing()
    {
        Raise(nameof(EditingApps));
        Raise(nameof(AppsVisibility));
        Raise(nameof(DefaultNoteVisibility));
        Raise(nameof(CanDelete));
        Raise(nameof(EditingHint));
        ProfileNameText = Editing.Name;
        if (Device.SoftwareMode == true)
        {
            DpiText = (Editing.Dpi ?? Device.Dpi)?.ToString() ?? "";
            int? hz = Editing.RateHz ?? Device.ReportRateHz;
            SelectedRate = hz is int rate ? rate + " Hz" : "";
        }

        RefreshButtonTexts();
    }

    public void RefreshActive()
    {
        Raise(nameof(ActiveText));
        Raise(nameof(EditingHint));
    }

    public string ButtonsModeText => Device.SoftwareMode == true
        ? "Software mode: these buttons work while WinTune is running. They are stored in the mouse only when you press Save to onboard profile."
        : "Saved profile in charge: these are the buttons stored in the mouse (" + (SelectedProfile?.Name ?? "active profile") + "). Changes here are written straight into it.";

    /// <summary>Shows the buttons of the mode in use: software (WinTune) or the profile saved in the mouse.</summary>
    public void RefreshButtonTexts()
    {
        for (int i = 0; i < _buttonTexts.Length; i++)
        {
            if (Device.SoftwareMode == true)
            {
                _buttonTexts[i] = LogitechButtons.DescribeBinding(Editing.Buttons[i], i);
            }
            else
            {
                _buttonTexts[i] = ButtonActions is not null && i < ButtonActions.Length ? LogitechButtons.Describe(ButtonActions[i]) : "-";
            }
        }

        Raise(nameof(Button0));
        Raise(nameof(Button1));
        Raise(nameof(Button2));
        Raise(nameof(Button3));
        Raise(nameof(Button4));
        Raise(nameof(ButtonsModeText));
    }

    /// <summary>Opens the editor for a button.</summary>
    public void SelectButton(int index)
    {
        _editIndex = index;
        _pending = null;
        _pendingKey = 0;
        PendingMacroId = null;
        PendingText = "Choose the new action in one of the tabs.";
        Raise(nameof(EditIndex));
        Raise(nameof(EditorVisibility));
        Raise(nameof(EditorTitle));
        Raise(nameof(EditorInfo));
    }

    /// <summary>An action chosen from a list (functions, shortcuts, media).</summary>
    public void Choose(byte[] action)
    {
        _pending = action;
        _pendingKey = 0;
        PendingMacroId = null;
        PendingText = "New action: " + LogitechButtons.Describe(action) + ".";
    }

    /// <summary>A key chosen on the drawn keyboard, together with the modifiers ticked above it.</summary>
    public void ChooseKey(byte code)
    {
        _pendingKey = code;
        RebuildKey();
    }

    private void RebuildKey()
    {
        if (_pendingKey == 0)
        {
            return;
        }

        byte mods = (byte)((_ctrl ? 1 : 0) | (_shift ? 2 : 0) | (_alt ? 4 : 0) | (_win ? 8 : 0));
        PendingMacroId = null;
        _pending = LogitechButtons.Key(mods, _pendingKey);
        PendingText = "New action: " + LogitechButtons.Describe(_pending) + ".";
    }

    /// <summary>The action chosen in the editor, as the 4 bytes stored in the profile (null: nothing chosen yet).</summary>
    public byte[]? BuildAction() => PendingMacroId is null ? _pending : null;

    /// <summary>The macro chosen in the Macros tab (null: none).</summary>
    public string? PendingMacroId { get; private set; }

    /// <summary>Macros offered in the Macros tab.</summary>
    public List<MouseMacro> MacroItems => AppSettings.Current.Macros.ToList();

    public Visibility NoMacrosVisibility => AppSettings.Current.Macros.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    public void ChooseMacro(MouseMacro macro)
    {
        _pending = null;
        _pendingKey = 0;
        PendingMacroId = macro.Id;
        PendingText = "New action: macro \"" + macro.Name + "\".";
    }

    public void RefreshMacros()
    {
        Raise(nameof(MacroItems));
        Raise(nameof(NoMacrosVisibility));
        RefreshButtonTexts();
    }

    public Visibility ModeVisibility => Device.HasProfiles ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>True when the software is in charge (or the mouse has no saved profile).</summary>
    public bool SoftwareMode => Device.SoftwareMode != false;

    /// <summary>DPI and report rate can be changed only while the software is in charge.</summary>
    public bool ControlsEnabled => SoftwareMode;

    public Visibility SoftwareSectionVisibility => Device.SoftwareMode == true ? Visibility.Visible : Visibility.Collapsed;

    public Visibility NotSoftwareVisibility => Device.SoftwareMode == true ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Shows the DPI and report rate the mouse reports now.</summary>
    public void ReloadValues()
    {
        DpiText = Device.Dpi?.ToString() ?? "";
        SelectedRate = Device.ReportRateHz is int hz ? hz + " Hz" : "";
        Raise(nameof(DpiInfo));
        Raise(nameof(Features));
    }

    public void RefreshMode()
    {
        Raise(nameof(SoftwareMode));
        Raise(nameof(ControlsEnabled));
        Raise(nameof(SoftwareSectionVisibility));
        Raise(nameof(NotSoftwareVisibility));
        RefreshButtonTexts();
    }

    public Visibility DpiVisibility => Device.HasDpi ? Visibility.Visible : Visibility.Collapsed;

    public Visibility RateVisibility => Device.HasReportRate ? Visibility.Visible : Visibility.Collapsed;

    public string DpiInfo => Device.DpiMax > 0
        ? "Range " + Device.DpiMin + " - " + Device.DpiMax + ", step " + Device.DpiStep
        : "";

    public string DpiText
    {
        get => _dpiText;
        set
        {
            if (value != _dpiText)
            {
                _dpiText = value;
                Raise();
            }
        }
    }

    public List<string> Rates { get; }

    public string SelectedRate
    {
        get => _selectedRate;
        set
        {
            if (value != _selectedRate)
            {
                _selectedRate = value;
                Raise();
            }
        }
    }

    public string Features => "Features: " + Device.FeatureList
        + (Device.Trace.Count > 0 ? "\n" + string.Join("\n", Device.Trace) : "");

    public string Status
    {
        get => _status;
        set
        {
            if (value != _status)
            {
                _status = value;
                Raise();
            }
        }
    }
}

/// <summary>A step in the list of the macro editor.</summary>
public sealed record MacroStepRow(int Index, string Text);

/// <summary>Editor of the macros (shared by all the mice).</summary>
public sealed partial class MacroEditorViewModel : ObservableObject
{
    /// <summary>One editor for the whole app: the Mouse and Keyboard pages show the same macros.</summary>
    public static MacroEditorViewModel Shared { get; } = new();

    private string _selectedName = "";
    private string _nameText = "";
    private int _kindIndex;
    private string _keyChoice = LogitechButtons.Keys[0].Name;
    private string _msText = "50";
    private string _text = "";
    private int _mouseIndex;
    private bool _recording;
    private bool _recordDelays = true;
    private string _status = "";

    public static readonly string[] Kinds = { "Press", "Down", "Up", "Delay", "Text", "Click", "MouseDown", "MouseUp" };

    public List<string> KindNames { get; } = new()
    {
        "Press a key", "Hold down a key", "Release a key", "Wait", "Type text", "Mouse click", "Hold down a mouse button", "Release a mouse button",
    };

    public static readonly string[] Modes = { "Once", "WhileHeld", "Toggle", "Hold" };

    public List<string> ModeNames { get; } = new()
    {
        "Play once", "Repeat while the button is held", "Repeat until pressed again", "Keep held while the button is held",
    };

    public List<string> KeyChoices { get; } = LogitechButtons.Keys.Select(k => k.Name).ToList();

    public List<string> MouseChoices { get; } = LogitechButtons.MouseNames.ToList();

    public List<string> MacroNames => AppSettings.Current.Macros.Select(m => m.Name).ToList();

    public MouseMacro? Current => AppSettings.Current.Macros.FirstOrDefault(m => m.Name == _selectedName);

    public Visibility EditorVisibility => Current is null ? Visibility.Collapsed : Visibility.Visible;

    public Visibility EmptyVisibility => AppSettings.Current.Macros.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    public string SelectedName
    {
        get => _selectedName;
        set
        {
            if (value is null || value == _selectedName)
            {
                return;
            }

            _selectedName = value;
            Raise();
            Show();
        }
    }

    public string NameText
    {
        get => _nameText;
        set
        {
            _nameText = value ?? "";
            Raise();
        }
    }

    public List<MacroStepRow> Steps => Current is MouseMacro m
        ? m.Steps.Select((s, i) => new MacroStepRow(i, (i + 1) + ".  " + LogitechButtons.DescribeStep(s))).ToList()
        : new List<MacroStepRow>();

    public Visibility EmptyStepsVisibility => Current is MouseMacro m && m.Steps.Count > 0 ? Visibility.Collapsed : Visibility.Visible;

    public int ModeIndex
    {
        get => Current is MouseMacro m ? Math.Max(0, Array.IndexOf(Modes, m.Mode)) : 0;
        set
        {
            if (Current is MouseMacro m && value >= 0 && value < Modes.Length)
            {
                m.Mode = Modes[value];
                AppSettings.Current.Save();
                Raise();
            }
        }
    }

    public int KindIndex
    {
        get => _kindIndex;
        set
        {
            if (value < 0)
            {
                return;
            }

            _kindIndex = value;
            Raise();
            Raise(nameof(KeyVisibility));
            Raise(nameof(MsVisibility));
            Raise(nameof(TextVisibility));
            Raise(nameof(MouseVisibility));
        }
    }

    public Visibility KeyVisibility => _kindIndex <= 2 ? Visibility.Visible : Visibility.Collapsed;

    public Visibility MsVisibility => _kindIndex == 3 ? Visibility.Visible : Visibility.Collapsed;

    public Visibility TextVisibility => _kindIndex == 4 ? Visibility.Visible : Visibility.Collapsed;

    public Visibility MouseVisibility => _kindIndex >= 5 ? Visibility.Visible : Visibility.Collapsed;

    public string KeyChoice { get => _keyChoice; set { _keyChoice = value ?? _keyChoice; Raise(); } }

    public string MsText { get => _msText; set { _msText = value ?? ""; Raise(); } }

    public string Text { get => _text; set { _text = value ?? ""; Raise(); } }

    public int MouseIndex { get => _mouseIndex; set { _mouseIndex = Math.Max(0, value); Raise(); } }

    public bool RecordDelays { get => _recordDelays; set { _recordDelays = value; Raise(); } }

    public bool Recording
    {
        get => _recording;
        set
        {
            _recording = value;
            Raise();
            Raise(nameof(RecordText));
        }
    }

    public string RecordText => _recording ? "Stop recording" : "Record";

    public string Status
    {
        get => _status;
        set
        {
            _status = value;
            Raise();
        }
    }

    /// <summary>The step described by the inputs, or null with a message.</summary>
    public MacroStep? BuildStep()
    {
        string kind = Kinds[Math.Clamp(_kindIndex, 0, Kinds.Length - 1)];
        var step = new MacroStep { Kind = kind };
        if (_kindIndex <= 2)
        {
            step.Key = LogitechButtons.Keys.First(k => k.Name == _keyChoice).Code;
        }
        else if (kind == "Delay")
        {
            if (!int.TryParse(_msText.Trim(), out int ms) || ms < 1 || ms > 600000)
            {
                Status = "Type the pause in milliseconds (1 to 600000).";
                return null;
            }

            step.Ms = ms;
        }
        else if (kind == "Text")
        {
            if (_text.Length == 0)
            {
                Status = "Type the text first.";
                return null;
            }

            step.Text = _text;
        }
        else
        {
            step.Button = _mouseIndex;
        }

        return step;
    }

    public void Reload(string? select = null)
    {
        Raise(nameof(MacroNames));
        Raise(nameof(EmptyVisibility));
        string name = select ?? AppSettings.Current.Macros.FirstOrDefault()?.Name ?? "";
        _selectedName = "";
        if (name.Length > 0)
        {
            SelectedName = name;
        }
        else
        {
            Raise(nameof(SelectedName));
            Show();
        }
    }

    public void Show()
    {
        NameText = Current?.Name ?? "";
        Raise(nameof(Steps));
        Raise(nameof(EmptyStepsVisibility));
        Raise(nameof(ModeIndex));
        Raise(nameof(EditorVisibility));
    }
}
