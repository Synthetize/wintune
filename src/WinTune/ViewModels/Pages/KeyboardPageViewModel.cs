using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.Input;
using WinTune.Core;
using Wpf.Ui.Controls;

namespace WinTune.ViewModels;

/// <summary>
/// Keyboard page: key remapping with profiles (<see cref="Remap"/>), the shared macro editor,
/// and accented letters typed with a trigger key.
/// </summary>
public sealed partial class KeyboardPageViewModel : PageViewModel
{
    private bool _loading;
    private bool _enabled;
    private int _triggerIndex;

    public KeyboardPageViewModel()
    {
        Macro.MacrosChanged += Remap.RefreshMacros;

        // When an app starts or closes and the keyboard profile changes, the page shows it.
        KeyboardProfileService.ActiveChanged += () =>
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => Remap.RefreshActive());
    }

    public KeyRemapViewModel Remap { get; } = new();

    /// <summary>The macro editor, shared with the Mouse page.</summary>
    public MacroEditorViewModel Macro => MacroEditorViewModel.Shared;

    public ObservableCollection<KeyMappingRowViewModel> Rows { get; } = new();

    /// <summary>Shortcuts on: saved and applied at once.</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (value == _enabled)
            {
                return;
            }

            _enabled = value;
            Raise();

            if (!_loading)
            {
                AppSettings.Current.KeyboardEnabled = value;
                SaveAndApply(value
                    ? "Shortcuts turned on. Hold the trigger key and press a key of the table."
                    : "Shortcuts turned off.");
            }
        }
    }

    /// <summary>0 = Right Alt, 1 = Right Ctrl.</summary>
    public int TriggerIndex
    {
        get => _triggerIndex;
        set
        {
            if (value == _triggerIndex || value < 0)
            {
                return;
            }

            _triggerIndex = value;
            Raise();

            if (!_loading)
            {
                AppSettings.Current.KeyboardTrigger = value == 1 ? KeyboardService.RightCtrl : KeyboardService.RightAlt;
                SaveAndApply("Trigger key changed.");
            }
        }
    }

    /// <summary>Reads the saved settings; the table only the first time, so unsaved edits are kept.</summary>
    public void Load()
    {
        _loading = true;
        try
        {
            AppSettings settings = AppSettings.Current;
            Enabled = settings.KeyboardEnabled;
            TriggerIndex = settings.KeyboardTrigger == KeyboardService.RightCtrl ? 1 : 0;

            if (Rows.Count == 0)
            {
                LoadRows(settings.KeyboardMappings);
            }
        }
        finally
        {
            _loading = false;
        }

        Remap.Load();
    }

    private void LoadRows(IEnumerable<KeyMapping> mappings)
    {
        Rows.Clear();
        foreach (KeyMapping mapping in mappings)
        {
            Rows.Add(new KeyMappingRowViewModel(mapping));
        }
    }

    [RelayCommand]
    private void Save()
    {
        var mappings = Rows.Select(r => r.ToMapping()).Where(m => m.Key.Length > 0 || m.Normal.Length > 0).ToList();

        foreach (KeyMapping mapping in mappings)
        {
            if (mapping.Key.Length != 1 || KeyboardService.ResolveVk(mapping.Key) == 0)
            {
                ShowMessage("Invalid key", "\"" + mapping.Key + "\" is not a single key of the keyboard.", InfoBarSeverity.Warning);
                return;
            }

            if (mapping.Normal.Length == 0)
            {
                ShowMessage("Missing letter", "The key \"" + mapping.Key + "\" has no letter to type.", InfoBarSeverity.Warning);
                return;
            }
        }

        string? duplicate = mappings.GroupBy(m => m.Key, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1)?.Key;
        if (duplicate is not null)
        {
            ShowMessage("Repeated key", "The key \"" + duplicate + "\" appears more than once.", InfoBarSeverity.Warning);
            return;
        }

        AppSettings.Current.KeyboardMappings = mappings;
        SaveAndApply("Shortcuts saved.");
    }

    [RelayCommand]
    private void AddRow() => Rows.Add(new KeyMappingRowViewModel(new KeyMapping()));

    [RelayCommand]
    private void RemoveRow(KeyMappingRowViewModel? row)
    {
        if (row != null)
        {
            Rows.Remove(row);
        }
    }

    [RelayCommand]
    private void Defaults()
    {
        LoadRows(KeyMapping.Defaults());
        ShowMessage("Default table loaded", "Press \"Save shortcuts\" to use it.", InfoBarSeverity.Informational);
    }

    private void SaveAndApply(string successMessage)
    {
        try
        {
            AppSettings.Current.Save();
            KeyboardService.Apply();

            // The trigger key cannot be remapped, and the reminders of the accented letters change.
            Remap.RefreshReserved();
            string? conflict = Remap.ReservedConflict();
            ShowMessage(successMessage, conflict ?? "", conflict is null ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
        }
        catch (Exception ex)
        {
            ShowMessage("Could not apply", ex.Message, InfoBarSeverity.Error);
        }
    }
}
