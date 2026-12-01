using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using WinTune.Core;
using WinTune.Views;

namespace WinTune.ViewModels;

/// <summary>Commands of the macro editor.</summary>
public sealed partial class MacroEditorViewModel
{
    private DateTime _lastRecorded;

    /// <summary>The macros changed (saved already): the mouse cards refresh their Macros tab.</summary>
    public event Action? MacrosChanged;

    private void Changed()
    {
        AppSettings.Current.Save();
        MacrosChanged?.Invoke();
    }

    [RelayCommand]
    private void NewMacro()
    {
        List<MouseMacro> macros = AppSettings.Current.Macros;
        string name = NameText.Trim();
        if (name.Length == 0 || macros.Any(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            int n = macros.Count + 1;
            do
            {
                name = "Macro " + n++;
            }
            while (macros.Any(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase)));
        }

        macros.Add(new MouseMacro { Name = name });
        Changed();
        Reload(name);
        Status = "Macro \"" + name + "\" created. Add its steps, or record them.";
    }

    [RelayCommand]
    private void RenameMacro()
    {
        if (Current is not MouseMacro macro)
        {
            return;
        }

        string name = NameText.Trim();
        if (name.Length == 0 || name == macro.Name)
        {
            Status = "Type the new name in the macro box first, then press Rename.";
            return;
        }

        if (AppSettings.Current.Macros.Any(m => m != macro && m.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            Status = "Another macro already has this name.";
            return;
        }

        string old = macro.Name;
        macro.Name = name;
        Changed();
        Reload(name);
        Status = "Macro \"" + old + "\" renamed to \"" + name + "\".";
    }

    [RelayCommand]
    private async Task DeleteMacroAsync()
    {
        if (Current is not MouseMacro macro)
        {
            return;
        }

        if (!await Dialogs.ConfirmAsync("Delete the macro?", "\"" + macro.Name + "\" is deleted. Buttons using it go back to their normal function.", "Delete"))
        {
            return;
        }

        // Buttons of the software profiles that played this macro go back to normal.
        string binding = LogitechButtons.MacroPrefix + macro.Id;
        foreach (MouseSaved saved in AppSettings.Current.Mouse.Values)
        {
            foreach (SoftwareProfile p in saved.EnsureProfiles())
            {
                for (int i = 0; i < p.Buttons.Length; i++)
                {
                    if (p.Buttons[i] == binding)
                    {
                        p.Buttons[i] = "";
                    }
                }
            }
        }

        AppSettings.Current.Macros.Remove(macro);
        Changed();
        Reload();
        Status = "Macro \"" + macro.Name + "\" deleted.";
        await MouseProfileService.RefreshAsync();
    }

    [RelayCommand]
    private void AddStep()
    {
        if (Current is MouseMacro macro && BuildStep() is MacroStep step)
        {
            macro.Steps.Add(step);
            Changed();
            Show();
            Status = "";
        }
    }

    [RelayCommand]
    private void QuickClick(string button)
    {
        if (Current is MouseMacro macro && int.TryParse(button, out int index))
        {
            macro.Steps.Add(new MacroStep { Kind = "Click", Button = index });
            Changed();
            Show();
        }
    }

    [RelayCommand]
    private void StepUp(MacroStepRow row) => MoveStep(row, -1);

    [RelayCommand]
    private void StepDown(MacroStepRow row) => MoveStep(row, 1);

    [RelayCommand]
    private void RemoveStep(MacroStepRow row) => MoveStep(row, 0);

    private void MoveStep(MacroStepRow row, int delta)
    {
        if (Current is not MouseMacro macro || row.Index < 0 || row.Index >= macro.Steps.Count)
        {
            return;
        }

        int target = row.Index + delta;
        if (delta == 0)
        {
            macro.Steps.RemoveAt(row.Index);
        }
        else if (target >= 0 && target < macro.Steps.Count)
        {
            (macro.Steps[row.Index], macro.Steps[target]) = (macro.Steps[target], macro.Steps[row.Index]);
        }

        Changed();
        Show();
    }

    [RelayCommand]
    private async Task ClearStepsAsync()
    {
        if (Current is MouseMacro macro && macro.Steps.Count > 0
            && await Dialogs.ConfirmAsync("Remove all the steps?", "All the steps of \"" + macro.Name + "\" are removed.", "Remove"))
        {
            macro.Steps.Clear();
            Changed();
            Show();
        }
    }

    [RelayCommand]
    private async Task TestMacroAsync()
    {
        if (Current is not MouseMacro macro || macro.Steps.Count == 0)
        {
            Status = "The macro has no steps yet.";
            return;
        }

        List<MacroStep> steps = macro.Steps.ToList();
        for (int left = 3; left > 0; left--)
        {
            Status = "Playing \"" + macro.Name + "\" in " + left + " s: click where it should type...";
            await Task.Delay(1000);
        }

        Status = "Playing...";
        await Task.Run(() => MouseButtonService.PlaySteps(steps, System.Threading.CancellationToken.None));
        Status = "Done.";
    }

    [RelayCommand]
    private void ToggleRecord()
    {
        if (Current is null)
        {
            return;
        }

        Recording = !Recording;
        _lastRecorded = DateTime.MinValue;
        Status = Recording
            ? "Recording: type the keys and press the mouse buttons over WinTune. Press Stop recording when done."
            : "Recording stopped.";
    }

    /// <summary>Adds a recorded step (key or mouse button), with the pause since the previous one if wanted.</summary>
    public void AddRecorded(MacroStep step)
    {
        if (!Recording || Current is not MouseMacro macro)
        {
            return;
        }

        DateTime now = DateTime.UtcNow;
        if (RecordDelays && _lastRecorded != DateTime.MinValue)
        {
            int ms = (int)(now - _lastRecorded).TotalMilliseconds;
            if (ms >= 15)
            {
                macro.Steps.Add(new MacroStep { Kind = "Delay", Ms = ms });
            }
        }

        _lastRecorded = now;
        macro.Steps.Add(step);
        Changed();
        Show();
    }
}
