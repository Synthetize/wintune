using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WinTune.Core;
using WinTune.Views;
using Wpf.Ui.Controls;

namespace WinTune.ViewModels;

/// <summary>
/// Tools tab of Apps: the user's tools (install, start, start with Windows, configuration backup, profiles)
/// and the tools that run as scripts.
/// </summary>
public sealed partial class ToolPageViewModel : PageViewModel
{
    private bool _busy;
    private string _busyText = "";
    private DateTime _lastRead = DateTime.MinValue;
    private bool _beside;
    private List<object> _tools = new();

    public ToolPageViewModel()
    {
        _beside = ExternalToolService.InstallBesideWinTune;
    }

    // ---------- Where to install ----------

    /// <summary>Future installations go into a folder next to WinTune.</summary>
    public bool InstallBeside
    {
        get => _beside;
        set
        {
            if (value == _beside)
            {
                return;
            }

            _beside = value;
            Raise();
            Raise(nameof(FolderText));

            try
            {
                ExternalToolService.InstallBesideWinTune = value;
            }
            catch (Exception ex)
            {
                ShowMessage("Setting not saved", ex.Message, InfoBarSeverity.Error);
            }
        }
    }

    public string FolderText => _beside
        ? "Folder: " + ExternalToolService.ToolsFolder + ". Applies to future installations: programs already installed stay where they are."
        : "Future installations will use the folder chosen by the program installer.";

    // ---------- State ----------

    /// <summary>Installable programs first, then the tools that start as scripts.</summary>
    public List<object> Tools { get => _tools; private set { _tools = value; Raise(); } }

    public bool IsIdle => !_busy;

    public Visibility BusyVisibility => _busy ? Visibility.Visible : Visibility.Collapsed;

    public string BusyText { get => _busyText; private set { _busyText = value; Raise(); } }

    private void SetBusy(bool busy, string text)
    {
        _busy = busy;
        BusyText = text;
        Raise(nameof(IsIdle));
        Raise(nameof(BusyVisibility));
    }

    public async Task ActivateAsync()
    {
        // Reading the state takes a few seconds: when coming back to the page, reuse what was read recently.
        if (DateTime.Now - _lastRead < TimeSpan.FromMinutes(5))
        {
            return;
        }

        await RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (_busy)
        {
            return;
        }

        SetBusy(true, "Reading state...");
        try
        {
            await LoadStatusAsync();
        }
        catch (Exception ex)
        {
            ShowMessage("Reading state failed", ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            SetBusy(false, "");
        }
    }

    private async Task LoadStatusAsync()
    {
        List<ToolStatus> list = await ExternalToolService.GetStatusAsync();

        var items = new List<object>();
        items.AddRange(list.Select(s => new ToolViewModel(s)));
        items.AddRange(ExternalToolService.Scripts.Select(s => new ScriptToolViewModel(s)));
        Tools = items;
        _lastRead = DateTime.Now;
    }

    /// <summary>Runs an operation showing the wait, then reads the state of the tools again.</summary>
    private async Task RunAsync(string busyText, Func<Task> action)
    {
        if (_busy)
        {
            return;
        }

        SetBusy(true, busyText);
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            ShowMessage("Operation failed", ex.Message, InfoBarSeverity.Error);
        }

        try
        {
            await LoadStatusAsync();
        }
        catch
        {
            // The state stays as before: it can be read again with "Refresh state".
        }
        finally
        {
            SetBusy(false, "");
        }
    }

    // ---------- Installation ----------

    [RelayCommand]
    private async Task InstallAsync(object? item)
    {
        ToolViewModel? tool = item as ToolViewModel;
        if (tool is null)
        {
            return;
        }

        await RunAsync("Installing " + tool.Name + "...", async () =>
        {
            string? version = await WingetService.GetVersionAsync();
            if (version is null || WingetService.IsTooOld(version))
            {
                (bool ready, string reason) = await WingetService.InstallOrRepairAsync();
                if (!ready)
                {
                    ShowMessage("winget not available", reason, InfoBarSeverity.Error);
                    return;
                }
            }

            ExternalTool definition = tool.Status.Tool;
            string? location = ExternalToolService.InstallLocationFor(definition);
            if (location != null)
            {
                Directory.CreateDirectory(ExternalToolService.ToolsFolder);
            }

            (bool ok, string message) = await WingetService.InstallAsync(definition.WingetId, location);

            TweakEngine.LogChange("tool." + definition.Id, "install", ok ? "succeeded" : "failed: " + message);

            if (!ok)
            {
                ShowMessage("Installing " + tool.Name + " failed", message, InfoBarSeverity.Error);
                return;
            }

            // Not all installers accept the requested folder: check where it really ended up.
            string? exe = await Task.Run(() => ExternalToolService.FindExe(definition));

            if (exe is null)
            {
                ShowMessage(
                    tool.Name + " installed, but I cannot find it",
                    "Use \"Already installed: choose where\" to point to the program.",
                    InfoBarSeverity.Warning);
            }
            else if (location != null && !ExternalToolService.IsInside(exe, location))
            {
                ShowMessage(
                    tool.Name + " installed in a different folder",
                    "The installer did not use the WinTune folder: the program is in " + Path.GetDirectoryName(exe) + ".",
                    InfoBarSeverity.Warning);
            }
            else
            {
                ShowMessage(tool.Name + " installed", Path.GetDirectoryName(exe) ?? "", InfoBarSeverity.Success);
            }
        });
    }

    [RelayCommand]
    private async Task LocateAsync(object? item)
    {
        ToolViewModel? tool = item as ToolViewModel;
        if (tool is null)
        {
            return;
        }

        string exeName = tool.Status.Tool.ExeName;
        var dialog = new OpenFileDialog
        {
            Title = "Where is " + exeName + "?",
            Filter = exeName + "|" + exeName,
            CheckFileExists = true,
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        if (!string.Equals(Path.GetFileName(dialog.FileName), exeName, StringComparison.OrdinalIgnoreCase))
        {
            ShowMessage("Invalid file", "The file is required: " + exeName + ".", InfoBarSeverity.Error);
            return;
        }

        await RunAsync("Reading state...", () =>
        {
            ExternalToolService.SetManualPath(tool.Status.Tool, dialog.FileName);
            return Task.CompletedTask;
        });
    }

    // ---------- Start and close ----------

    [RelayCommand]
    private async Task OpenAsync(object? item)
    {
        ToolViewModel? tool = item as ToolViewModel;
        if (tool is null)
        {
            return;
        }

        await RunAsync("Starting " + tool.Name + "...", async () =>
        {
            ExternalToolService.Open(tool.Status);

            // A moment of waiting, so the state read again shows the program running.
            await Task.Delay(1500);
        });
    }

    [RelayCommand]
    private async Task CloseAsync(object? item)
    {
        ToolViewModel? tool = item as ToolViewModel;
        if (tool is null)
        {
            return;
        }

        await RunAsync("Closing " + tool.Name + "...", () => ExternalToolService.CloseAsync(tool.Status));
    }

    [RelayCommand]
    private void OpenFolder(object? item)
    {
        ToolViewModel? tool = item as ToolViewModel;
        if (tool?.Status.InstallFolder is not { Length: > 0 } folder)
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            ShowMessage("Could not open the folder", ex.Message, InfoBarSeverity.Error);
        }
    }

    [RelayCommand]
    private void RunScript(object? item)
    {
        ScriptToolViewModel? script = item as ScriptToolViewModel;
        if (script is null)
        {
            return;
        }

        try
        {
            ExternalToolService.RunScript(script.Tool);
            ShowMessage(
                script.Name + " starting",
                "A PowerShell window opened: the program appears after a few seconds.",
                InfoBarSeverity.Informational);
        }
        catch (Exception ex)
        {
            ShowMessage("Start failed", ex.Message, InfoBarSeverity.Error);
        }
    }

    // ---------- Start with Windows ----------

    /// <summary>The switch flips the state read last time.</summary>
    [RelayCommand]
    private async Task ToggleAutostartAsync(object? item)
    {
        ToolViewModel? tool = item as ToolViewModel;
        if (tool is null)
        {
            return;
        }

        bool enabled = !tool.IsAutostart;

        await RunAsync(enabled ? "Turning on start with Windows..." : "Turning off start with Windows...", async () =>
        {
            await ExternalToolService.SetAutostartAsync(tool.Status, enabled);

            TweakEngine.LogChange(
                "tool." + tool.Status.Tool.Id + ".startup",
                enabled ? "disabled" : "enabled",
                enabled ? "enabled" : "disabled");
        });
    }

    // ---------- Configuration ----------

    [RelayCommand]
    private async Task BackupAsync(object? item)
    {
        ToolViewModel? tool = item as ToolViewModel;
        if (tool is null)
        {
            return;
        }

        if (tool.Status.Backup != null)
        {
            bool replace = await Dialogs.ConfirmAsync(
                "Replace the saved configuration?",
                "The one saved on " + tool.Status.Backup.Date.ToString("dd/MM/yyyy") + " at " + tool.Status.Backup.Date.ToString("HH:mm")
                    + " will be replaced with the current configuration of " + tool.Name + ".",
                "Replace");

            if (!replace)
            {
                return;
            }
        }

        await RunAsync("Saving the configuration...", async () =>
        {
            ToolBackupInfo info = await ExternalToolService.BackupAsync(tool.Status);
            ShowMessage(
                "Configuration of " + tool.Name + " saved",
                info.FileCount + " files. It is also included when you export the profile.",
                InfoBarSeverity.Success);
        });
    }

    [RelayCommand]
    private async Task RestoreAsync(object? item)
    {
        ToolViewModel? tool = item as ToolViewModel;
        if (tool is null || tool.Status.Backup is null)
        {
            return;
        }

        bool confirmed = await Dialogs.ConfirmAsync(
            "Restore the configuration of " + tool.Name + "?",
            "The current files will be replaced with those saved on " + tool.Status.Backup.Date.ToString("dd/MM/yyyy")
                + " at " + tool.Status.Backup.Date.ToString("HH:mm") + "."
                + (tool.Status.IsRunning ? "\n\n" + tool.Name + " will be closed and reopened." : ""),
            "Restore");

        if (!confirmed)
        {
            return;
        }

        await RunAsync("Restoring the configuration...", async () =>
        {
            int count = await ExternalToolService.RestoreAsync(tool.Status);
            ShowMessage(
                "Configuration of " + tool.Name + " restored",
                count + " files put back in place.",
                InfoBarSeverity.Success);
        });
    }

    // ---------- Profiles that can be activated on the fly ----------

    [RelayCommand]
    private async Task ActivateProfileAsync(object? item)
    {
        ToolProfileViewModel? profile = item as ToolProfileViewModel;
        if (profile is null)
        {
            return;
        }

        ToolViewModel tool = profile.Owner;

        await RunAsync("Activating profile \"" + profile.Name + "\"...", async () =>
        {
            ExternalToolService.ActivateProfile(tool.Status, profile.FilePath);
            TweakEngine.LogChange("tool." + tool.Status.Tool.Id + ".profile", null, profile.Name);

            ShowMessage(
                "Profile \"" + profile.Name + "\" sent to " + tool.Name,
                "",
                InfoBarSeverity.Success);

            await Task.Delay(1500);
        });
    }
}
