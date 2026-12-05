using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using WinTune.Core;
using WinTune.Views;

namespace WinTune.ViewModels;

/// <summary>Commands of a mouse card (what the buttons of the Mouse page do).</summary>
public sealed partial class LogitechRowViewModel
{
    [RelayCommand]
    private void PickButton(string index)
    {
        if (int.TryParse(index, out int value))
        {
            ButtonStatus = "";
            SelectButton(value);
            RequestEdit();
        }
    }

    [RelayCommand]
    private void DpiPreset(string dpi) => DpiText = dpi;

    [RelayCommand]
    private void ChooseActionItem(ActionItem item) => Choose(item.Action);

    [RelayCommand]
    private void ChooseKeyCap(KeyCap key) => ChooseKey(key.Code);

    [RelayCommand]
    private void ChooseMacroItem(MouseMacro macro) => ChooseMacro(macro);

    [RelayCommand]
    private async Task SetButtonAsync()
    {
        if (PendingMacroId is string macroId)
        {
            await WriteMacroButtonAsync(macroId);
        }
        else if (BuildAction() is byte[] action)
        {
            await WriteButtonAsync(action);
        }
        else
        {
            ButtonStatus = "Choose an action in one of the tabs first.";
        }
    }

    [RelayCommand]
    private async Task DefaultButtonAsync()
    {
        if (EditIndex >= 0)
        {
            await WriteButtonAsync(LogitechButtons.Default(EditIndex));
        }
    }

    /// <summary>Programs with a window, offered when the list of running apps opens.</summary>
    public void RefreshRunningApps() => RunningApps = MouseProfileService.RunningWindowApps();

    [RelayCommand]
    private async Task AddRunningAppAsync() => await AddAppAsync(SelectedRunningApp);

    [RelayCommand]
    private async Task BrowseAppAsync()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Programs (*.exe)|*.exe", Title = "Choose the program" };
        if (dialog.ShowDialog() == true)
        {
            await AddAppAsync(dialog.FileName);
        }
    }

    [RelayCommand]
    private async Task RemoveAppAsync(string app)
    {
        Editing.Apps.Remove(app);
        AppSettings.Current.Save();
        ShowEditing();
        await MouseProfileService.RefreshAsync();
        RefreshActive();
    }

    [RelayCommand]
    private async Task SetModeAsync(bool? isChecked)
    {
        bool software = isChecked == true;
        Status = software ? "Switching to software mode..." : "Switching to the saved profile...";
        string? error = await LogitechService.SetSoftwareModeAsync(Device, software);
        RefreshMode();
        if (error is not null)
        {
            Status = error;
            return;
        }

        TweakEngine.LogChange("mouse." + Name, "softwareMode", software.ToString());
        MouseProfileService.GetSaved(Name).Software = software;
        AppSettings.Current.Save();

        // Software mode: the software profile in use (default, or the one of a running app) is applied.
        await MouseProfileService.RefreshAsync();
        string message = software
            ? "Software mode is on. Software profile in use: " + MouseProfileService.ActiveProfile + "."
            : "The saved profile is in charge now. DPI, report rate and buttons are those stored in the mouse.";

        // What the mouse really uses now (the saved profile's values after switching back).
        await LogitechService.RefreshValuesAsync(Device);
        ReloadValues();

        // Buttons: read again from the active profile of the mouse, so the saved profile shows its own buttons.
        SelectCurrentProfile();
        await LoadButtonsAsync();
        RefreshActive();
        ReloadProfiles();
        Status = message;
    }

    [RelayCommand]
    private async Task ApplyDpiAsync()
    {
        if (!int.TryParse(DpiText.Trim(), out int dpi))
        {
            Status = "Type the DPI as a number, for example 800.";
            return;
        }

        // Rounded to the step supported by the sensor.
        int step = Math.Max(1, Device.DpiStep);
        dpi = (int)Math.Round(dpi / (double)step) * step;

        SoftwareProfile soft = Editing;
        if (!IsEditingActive)
        {
            soft.Dpi = dpi;
            AppSettings.Current.Save();
            Status = dpi + " DPI saved in the software profile \"" + soft.Name + "\". It is used when that profile is in use.";
            return;
        }

        Status = "Applying " + dpi + " DPI...";
        (int? actual, string? error) = await LogitechService.SetDpiAsync(Device, dpi);
        if (error is not null)
        {
            Status = error;
            return;
        }

        soft.Dpi = actual ?? dpi;
        AppSettings.Current.Save();
        DpiText = soft.Dpi.ToString() ?? "";
        Status = "DPI is now " + DpiText + " (software profile \"" + soft.Name + "\").";
        TweakEngine.LogChange("mouse." + Name, "dpi", DpiText);
    }

    [RelayCommand]
    private async Task ApplyRateAsync()
    {
        string text = SelectedRate.Replace("Hz", "").Trim();
        if (!int.TryParse(text, out int hz))
        {
            Status = "Choose a report rate.";
            return;
        }

        SoftwareProfile soft = Editing;
        if (!IsEditingActive)
        {
            soft.RateHz = hz;
            AppSettings.Current.Save();
            Status = hz + " Hz saved in the software profile \"" + soft.Name + "\". It is used when that profile is in use.";
            return;
        }

        Status = "Applying " + hz + " Hz...";
        string? error = await LogitechService.SetReportRateAsync(Device, hz);
        if (error is not null)
        {
            Status = error;
            return;
        }

        soft.RateHz = hz;
        AppSettings.Current.Save();
        Status = "Report rate is now " + hz + " Hz (software profile \"" + soft.Name + "\").";
        TweakEngine.LogChange("mouse." + Name, "reportRate", hz + " Hz");
    }

    [RelayCommand]
    private async Task SaveProfileAsync()
    {
        if (SelectedProfile is not LogitechProfile profile)
        {
            return;
        }

        Status = "Saving into " + profile.Name + "...";
        await LogitechService.RefreshValuesAsync(Device);
        SoftwareProfile soft = Editing;
        if ((soft.Dpi ?? Device.Dpi) is not int dpi || (soft.RateHz ?? Device.ReportRateHz) is not int hz)
        {
            Status = "The current DPI or report rate could not be read: nothing was saved.";
            return;
        }

        // The buttons of the software profile shown on the page (normal function where nothing was set).
        // Macros are written in the mouse memory too, if they hold only keys and pauses.
        byte[]?[]? buttons = null;
        var macros = new Dictionary<int, byte[]>();
        if (soft.Buttons.Any(b => !string.IsNullOrEmpty(b)))
        {
            buttons = new byte[]?[5];
            for (int i = 0; i < 5; i++)
            {
                if (LogitechButtons.FindMacro(soft.Buttons[i]) is MouseMacro macro)
                {
                    byte[]? items = LogitechButtons.EncodeOnboard(macro, LogitechService.MacroCapacity(Device), out string? macroError);
                    if (items is null)
                    {
                        Status = macroError + " Nothing was saved.";
                        return;
                    }

                    macros[i] = items;
                }
                else
                {
                    buttons[i] = MouseButtonService.DecodeHex(soft.Buttons[i]) ?? LogitechButtons.Default(i);
                }
            }
        }


        (string? error, string? backup) = await LogitechService.SaveProfileAsync(Device, profile, dpi, hz, buttons, macros);
        RefreshMode();
        if (error is not null)
        {
            Status = error;
            return;
        }

        // The mouse may have applied the profile while it was written: the software profile in use is set again.
        await MouseProfileService.RefreshAsync();
        await LogitechService.RefreshValuesAsync(Device);
        ReloadValues();
        Status = "Saved " + dpi + " DPI and " + hz + " Hz" + (buttons is null ? "" : " and the buttons") + " from the software profile \"" + soft.Name + "\" into " + profile.Name
            + ". Backup of the old profile: " + backup;
        await LoadButtonsAsync();
        TweakEngine.LogChange("mouse." + Name, "saveProfile", profile.Name + " " + dpi + " DPI " + hz + " Hz");
    }

    private async Task WriteButtonAsync(byte[] action)
    {
        if (SelectedProfile is not LogitechProfile profile || EditIndex < 0)
        {
            return;
        }

        // The left button must stay usable: without it the mouse could not be used to undo the change.
        if (EditIndex == 0 && !(action[0] == 0x80 && action[1] == 0x01 && action[3] == 0x01))
        {
            ButtonStatus = "The left button must stay a left click, otherwise you could not click on the program to undo it.";
            return;
        }

        if (Device.SoftwareMode == true)
        {
            // Software mode: stored in the software profile being edited; nothing is written in the mouse.
            bool normal = action.SequenceEqual(LogitechButtons.Default(EditIndex));
            SoftwareProfile soft = Editing;
            soft.Buttons[EditIndex] = normal ? "" : MouseButtonService.EncodeHex(action);
            AppSettings.Current.Save();
            await MouseProfileService.RefreshAsync();
            RefreshButtonTexts();
            ButtonStatus = LogitechButtons.ButtonNames[EditIndex] + " is now: " + LogitechButtons.Describe(action)
                + " in the software profile \"" + soft.Name + "\"" + (IsEditingActive ? " (in use now)." : ".")
                + " Press \"Save to onboard profile\" only if you also want it inside the mouse.";
            TweakEngine.LogChange("mouse." + Name, "softwareButton" + EditIndex, LogitechButtons.Describe(action));
            return;
        }

        ButtonStatus = "Writing into " + profile.Name + "...";
        (string? error, string? backup) = await LogitechService.SetButtonAsync(Device, profile, EditIndex, action);
        if (error is not null)
        {
            ButtonStatus = error;
            return;
        }

        await LoadButtonsAsync();
        ButtonStatus = LogitechButtons.ButtonNames[EditIndex] + " is now: " + LogitechButtons.Describe(action)
            + ". It works while the profile saved in the mouse is in charge (Software mode off). Backup of the old profile: " + backup;
        TweakEngine.LogChange("mouse." + Name, "button" + EditIndex, LogitechButtons.Describe(action));
    }

    private async Task WriteMacroButtonAsync(string macroId)
    {
        MouseMacro? macro = AppSettings.Current.Macros.FirstOrDefault(m => m.Id == macroId);
        if (macro is null || EditIndex < 0)
        {
            return;
        }

        if (EditIndex == 0)
        {
            ButtonStatus = "The left button must stay a left click, otherwise you could not click on the program to undo it.";
            return;
        }

        string button = LogitechButtons.ButtonNames[EditIndex];
        if (Device.SoftwareMode == true)
        {
            SoftwareProfile soft = Editing;
            soft.Buttons[EditIndex] = LogitechButtons.MacroPrefix + macro.Id;
            AppSettings.Current.Save();
            await MouseProfileService.RefreshAsync();
            RefreshButtonTexts();
            ButtonStatus = button + " now plays the macro \"" + macro.Name + "\" in the software profile \"" + soft.Name + "\".";
            TweakEngine.LogChange("mouse." + Name, "softwareButton" + EditIndex, "macro " + macro.Name);
            return;
        }

        if (SelectedProfile is not LogitechProfile profile)
        {
            return;
        }

        byte[]? items = LogitechButtons.EncodeOnboard(macro, LogitechService.MacroCapacity(Device), out string? error);
        if (items is null)
        {
            ButtonStatus = error ?? "The macro cannot be stored in the mouse.";
            return;
        }

        ButtonStatus = "Writing the macro into " + profile.Name + "...";
        (string? writeError, string? backup) = await LogitechService.SetMacroButtonAsync(Device, profile, EditIndex, items);
        if (writeError is not null)
        {
            ButtonStatus = writeError;
            return;
        }

        await LoadButtonsAsync();
        ButtonStatus = button + " now plays the macro \"" + macro.Name + "\" from the mouse memory (" + profile.Name + "). Backup of the old profile: " + backup;
        TweakEngine.LogChange("mouse." + Name, "button" + EditIndex, "macro " + macro.Name);
    }

    [RelayCommand]
    private async Task NewSoftProfileAsync()
    {
        List<SoftwareProfile> profiles = Saved.EnsureProfiles();
        string name = ProfileNameText.Trim();
        if (name.Length == 0 || profiles.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            int n = profiles.Count;
            do
            {
                name = "New profile " + n++;
            }
            while (profiles.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)));
        }

        // The new profile starts as a copy of the one shown, so only the differences need to be set.
        SoftwareProfile from = Editing;
        profiles.Add(new SoftwareProfile
        {
            Name = name,
            Dpi = from.Dpi,
            RateHz = from.RateHz,
            Buttons = (string?[])from.Buttons.Clone(),
        });
        AppSettings.Current.Save();
        ReloadProfiles(name);
        Status = "Profile \"" + name + "\" created as a copy of \"" + from.Name + "\". Type a name in the profile box and press Rename to change it, then add the apps that turn it on.";
        await MouseProfileService.RefreshAsync();
    }

    [RelayCommand]
    private async Task RenameSoftProfileAsync()
    {
        string name = ProfileNameText.Trim();
        SoftwareProfile profile = Editing;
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
        AppSettings.Current.Save();
        await MouseProfileService.RefreshAsync();
        ReloadProfiles(name);
        RefreshActive();
        Status = "Profile \"" + old + "\" renamed to \"" + name + "\".";
    }

    [RelayCommand]
    private async Task DeleteSoftProfileAsync()
    {
        if (Editing.IsDefault)
        {
            return;
        }

        SoftwareProfile profile = Editing;
        if (!await Dialogs.ConfirmAsync("Delete the software profile?", "\"" + profile.Name + "\" and its settings are deleted.", "Delete"))
        {
            return;
        }

        Saved.Profiles.Remove(profile);
        AppSettings.Current.Save();
        await MouseProfileService.RefreshAsync();
        ReloadProfiles(Saved.Default.Name);
        RefreshActive();
        Status = "Profile \"" + profile.Name + "\" deleted.";
    }

    private async Task AddAppAsync(string app)
    {
        if (Editing.IsDefault || string.IsNullOrWhiteSpace(app))
        {
            Status = "Choose a program first.";
            return;
        }

        string name = MouseProfileService.NormalizeApp(app);
        SoftwareProfile? owner = Saved.EnsureProfiles().FirstOrDefault(p => p.Apps.Any(a => MouseProfileService.NormalizeApp(a) == name));
        if (owner is not null)
        {
            Status = name + " is already in the profile \"" + owner.Name + "\".";
            return;
        }

        Editing.Apps.Add(name);
        AppSettings.Current.Save();
        ShowEditing();
        await MouseProfileService.RefreshAsync();
        RefreshActive();
        Status = "While " + name + " runs, the profile \"" + Editing.Name + "\" is used.";
    }
}
