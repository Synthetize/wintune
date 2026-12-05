using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WinTune.Core;
using WinTune.Views;

namespace WinTune.ViewModels;

/// <summary>Commands of the key remapping and the layout of the drawn keyboard.</summary>
public sealed partial class KeyRemapViewModel
{
    // ---------- Drawn keyboard ----------

    /// <summary>Tenkeyless US keyboard: (label, USB code, width in key units, gap before in key units).</summary>
    private static List<List<RemapKeyViewModel>> BuildLayout()
    {
        static RemapKeyViewModel K(string name, byte code, double units = 1, double gap = 0) => new(name, code, units, gap);
        static byte L(char c) => (byte)(0x04 + c - 'A');

        var rows = new List<List<RemapKeyViewModel>>();

        // The function row stands a little apart from the rest, as on a real keyboard.
        static RemapKeyViewModel F(string name, byte code, double gap = 0) => new(name, code, 1, gap, 12);

        var r0 = new List<RemapKeyViewModel> { F("Esc", 0x29) };
        for (int i = 1; i <= 12; i++)
        {
            double gap = i == 1 ? 1 : i is 5 or 9 ? 0.5 : 0;
            r0.Add(F("F" + i, (byte)(0x39 + i), gap));
        }

        r0.Add(F("PrtSc", 0x46, 0.25));
        r0.Add(F("ScrLk", 0x47));
        r0.Add(F("Pause", 0x48));
        rows.Add(r0);

        var r1 = new List<RemapKeyViewModel> { K("`", 0x35) };
        for (int i = 1; i <= 9; i++)
        {
            r1.Add(K(i.ToString(), (byte)(0x1D + i)));
        }

        r1.Add(K("0", 0x27));
        r1.Add(K("-", 0x2D));
        r1.Add(K("=", 0x2E));
        r1.Add(K("Backspace", 0x2A, 2));
        r1.Add(K("Ins", 0x49, 1, 0.25));
        r1.Add(K("Home", 0x4A));
        r1.Add(K("PgUp", 0x4B));
        rows.Add(r1);

        var r2 = new List<RemapKeyViewModel> { K("Tab", 0x2B, 1.5) };
        r2.AddRange("QWERTYUIOP".Select(c => K(c.ToString(), L(c))));
        r2.Add(K("[", 0x2F));
        r2.Add(K("]", 0x30));
        r2.Add(K("\\", 0x31, 1.5));
        r2.Add(K("Del", 0x4C, 1, 0.25));
        r2.Add(K("End", 0x4D));
        r2.Add(K("PgDn", 0x4E));
        rows.Add(r2);

        var r3 = new List<RemapKeyViewModel> { K("Caps", 0x39, 1.75) };
        r3.AddRange("ASDFGHJKL".Select(c => K(c.ToString(), L(c))));
        r3.Add(K(";", 0x33));
        r3.Add(K("'", 0x34));
        r3.Add(K("Enter", 0x28, 2.25));
        rows.Add(r3);

        var r4 = new List<RemapKeyViewModel> { K("Shift", 0xE1, 2.25) };
        r4.AddRange("ZXCVBNM".Select(c => K(c.ToString(), L(c))));
        r4.Add(K(",", 0x36));
        r4.Add(K(".", 0x37));
        r4.Add(K("/", 0x38));
        r4.Add(K("Shift", 0xE5, 2.75));
        r4.Add(K("↑", 0x52, 1, 1.25));
        rows.Add(r4);

        rows.Add(new List<RemapKeyViewModel>
        {
            K("Ctrl", 0xE0, 1.25), K("Win", 0xE3, 1.25), K("Alt", 0xE2, 1.25), K("Space", 0x2C, 6.25),
            K("Alt", 0xE6, 1.25), K("Win", 0xE7, 1.25), K("Menu", 0x65, 1.25), K("Ctrl", 0xE4, 1.25),
            K("←", 0x50, 1, 0.25), K("↓", 0x51), K("→", 0x4F),
        });

        return rows;
    }

    [RelayCommand]
    private void SelectKey(RemapKeyViewModel? key)
    {
        if (key is null || key.IsReserved)
        {
            return;
        }

        Select(key.Code);
        Status = "";
        EditRequested?.Invoke();
    }

    [RelayCommand]
    private void SelectRemapped(RemappedKeyRow? row)
    {
        if (row is not null && row.Code != ReservedCode)
        {
            Select(row.Code);
            EditRequested?.Invoke();
        }
    }

    [RelayCommand]
    private void Detect() => IsDetecting = !IsDetecting;

    /// <summary>Stops waiting for a key (the page was left).</summary>
    public void CancelDetect()
    {
        if (_detecting)
        {
            IsDetecting = false;
        }
    }

    // ---------- Action of the selected key ----------

    [RelayCommand]
    private void ChooseActionItem(ActionItem? item)
    {
        if (item is not null)
        {
            _pendingKey = 0;
            Choose(item.Action);
        }
    }

    [RelayCommand]
    private void ChooseKeyCap(KeyCap? key)
    {
        if (key is not null)
        {
            _pendingKey = key.Code;
            RebuildKey();
        }
    }

    [RelayCommand]
    private void ChooseMacroItem(MouseMacro? macro)
    {
        if (macro is not null)
        {
            _pendingKey = 0;
            Choose(Array.Empty<byte>(), LogitechButtons.MacroPrefix + macro.Id);
        }
    }

    [RelayCommand]
    private void SetKey()
    {
        if (_selected == 0)
        {
            return;
        }

        if (_pendingMacro is null && _pending is null)
        {
            Status = "Choose the new action first.";
            return;
        }

        string binding = _pendingMacro ?? MouseButtonService.EncodeHex(_pending);
        string name = LogitechButtons.KeyName(_selected);

        // The key itself, without modifiers, is the same as no change.
        if (_pendingMacro is null && _pending is { Length: 4 } a && a[0] == 0x80 && a[1] == 0x02 && a[2] == 0 && a[3] == _selected)
        {
            ClearKey();
            return;
        }

        Editing.Keys[Hex(_selected)] = binding;
        SaveAndApply();
        ShowEditing();
        Status = name + " → " + DescribeBinding(binding) + " in the profile \"" + Editing.Name + "\".";
        PendingText = "";
    }

    [RelayCommand]
    private void ClearKey()
    {
        if (_selected == 0)
        {
            return;
        }

        string name = LogitechButtons.KeyName(_selected);
        if (Editing.Keys.Remove(Hex(_selected)))
        {
            SaveAndApply();
            ShowEditing();
        }

        _pending = null;
        _pendingMacro = null;
        PendingText = "";
        Status = name + " works normally again in the profile \"" + Editing.Name + "\".";
    }

    [RelayCommand]
    private void RemoveRemapped(RemappedKeyRow? row)
    {
        if (row is null)
        {
            return;
        }

        if (Editing.Keys.Remove(Hex(row.Code)))
        {
            SaveAndApply();
            ShowEditing();
            Status = row.Key + " works normally again in the profile \"" + Editing.Name + "\".";
        }
    }

    // ---------- Profiles ----------

    [RelayCommand]
    private void NewProfile()
    {
        List<KeyboardProfile> profiles = Saved.EnsureProfiles();
        string name = ProfileNameText.Trim();
        if (name.Length == 0 || profiles.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            int n = profiles.Count;
            do
            {
                name = "Profile " + n++;
            }
            while (profiles.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)));
        }

        profiles.Add(new KeyboardProfile { Name = name });
        SaveAndApply();
        ReloadProfiles(name);
        Status = "Profile \"" + name + "\" created. Add the apps that turn it on, then remap its keys in the Remap tab.";
    }

    [RelayCommand]
    private void RenameProfile()
    {
        KeyboardProfile profile = Editing;
        string name = ProfileNameText.Trim();
        if (name.Length == 0 || name == profile.Name)
        {
            Status = "Type the new name in the profile box first, then press Rename.";
            return;
        }

        if (Saved.EnsureProfiles().Any(p => p != profile && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            Status = "Another profile already has this name.";
            return;
        }

        string old = profile.Name;
        profile.Name = name;
        SaveAndApply();
        ReloadProfiles(name);
        Status = "Profile \"" + old + "\" renamed to \"" + name + "\".";
    }

    [RelayCommand]
    private async Task DeleteProfileAsync()
    {
        KeyboardProfile profile = Editing;
        if (profile.IsDefault)
        {
            return;
        }

        if (!await Dialogs.ConfirmAsync("Delete the keyboard profile?", "\"" + profile.Name + "\" and its remapped keys are deleted.", "Delete"))
        {
            return;
        }

        Saved.Profiles.Remove(profile);
        SaveAndApply();
        ReloadProfiles(Saved.Default.Name);
        Status = "Profile \"" + profile.Name + "\" deleted.";
    }

    [RelayCommand]
    private void AddRunningApp() => AddApp(SelectedRunningApp);

    [RelayCommand]
    private void BrowseApp()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Program that turns on the profile \"" + Editing.Name + "\"",
            Filter = "Programs (*.exe)|*.exe",
            CheckFileExists = true,
        };

        if (dialog.ShowDialog() == true)
        {
            AddApp(dialog.FileName);
        }
    }

    [RelayCommand]
    private void RemoveApp(string? app)
    {
        if (app is null || !Editing.Apps.Remove(app))
        {
            return;
        }

        SaveAndApply();
        ShowEditing();
        Status = app + " no longer turns on the profile \"" + Editing.Name + "\".";
    }

    private void AddApp(string app)
    {
        if (Editing.IsDefault || string.IsNullOrWhiteSpace(app))
        {
            Status = Editing.IsDefault ? "Default has no apps: create or choose another profile." : "Choose a program first.";
            return;
        }

        string name = MouseProfileService.NormalizeApp(app);
        KeyboardProfile? owner = Saved.EnsureProfiles().FirstOrDefault(p => p.Apps.Any(a => MouseProfileService.NormalizeApp(a) == name));
        if (owner is not null)
        {
            Status = name + " is already in the profile \"" + owner.Name + "\".";
            return;
        }

        Editing.Apps.Add(name);
        SelectedRunningApp = "";
        SaveAndApply();
        ShowEditing();
        Status = "While " + name + " runs, the keyboard profile \"" + Editing.Name + "\" is used.";
    }
}
