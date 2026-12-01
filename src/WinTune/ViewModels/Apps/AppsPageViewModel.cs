using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using WinTune.Core;
using Wpf.Ui.Controls;

namespace WinTune.ViewModels.Apps;

/// <summary>
/// State shared by the sections of the Apps page: the message bar, winget, the operation in progress
/// and the apps known to be installed.
/// </summary>
public sealed class AppsPageViewModel : ObservableObject
{
    private string _messageTitle = "";
    private string _message = "";
    private InfoBarSeverity _severity = InfoBarSeverity.Informational;
    private bool _messageOpen;
    private bool _working;
    private string _wingetStatus = "Checking winget...";
    private bool _checkingWinget;
    private bool _firstLoadDone;
    private string _section = "Updates";

    public AppsPageViewModel()
    {
        Startup = new StartupSectionViewModel(this);
        Preinstalled = new PreinstalledSectionViewModel(this);
        Uninstall = new UninstallSectionViewModel(this);
        Updates = new UpdatesSectionViewModel(this);
        Install = new InstallSectionViewModel(this);
    }

    public UpdatesSectionViewModel Updates { get; }

    public InstallSectionViewModel Install { get; }

    public StartupSectionViewModel Startup { get; }

    public PreinstalledSectionViewModel Preinstalled { get; }

    public UninstallSectionViewModel Uninstall { get; }

    /// <summary>winget answered: installing, updating and uninstalling are possible.</summary>
    public bool WingetReady { get; set; }

    /// <summary>IDs of the installed apps (null until read).</summary>
    public HashSet<string>? InstalledIds { get; set; }

    /// <summary>An installation, update or uninstallation is running: the others wait.</summary>
    public bool Working
    {
        get => _working;
        set
        {
            if (value != _working)
            {
                _working = value;
                Raise();
                Raise(nameof(NotWorking));
            }
        }
    }

    public bool NotWorking => !_working;

    /// <summary>Apps were uninstalled: the install list updates its "Installed" marks.</summary>
    public event Action? InstalledChanged;

    public void RaiseInstalledChanged() => InstalledChanged?.Invoke();

    // ---- Loading ----

    /// <summary>
    /// Called every time the page is shown. The lists saved on this PC are read again;
    /// winget and the slow lists only the first time.
    /// </summary>
    public async Task LoadAsync()
    {
        if (Working)
        {
            // During an operation the lists stay as they are, so the state of the rows is not lost.
            return;
        }

        Install.LoadFromProfile();
        Startup.Load();
        _ = Updates.LoadBackgroundStateAsync();

        if (_firstLoadDone)
        {
            return;
        }

        _firstLoadDone = true;

        await CheckWingetAsync();
        await Install.RefreshInstalledAsync();
        await Preinstalled.LoadAsync();
        await Updates.LoadAsync();
        await LoadUninstallIfShownAsync();
    }

    /// <summary>A tab was opened: Updates, Install, Uninstall, Preinstalled or Startup.</summary>
    public async Task ShowSectionAsync(string section)
    {
        _section = section;
        await LoadUninstallIfShownAsync();
    }

    // The list of installed programs is slow to read: it is loaded the first time its tab is opened.
    private async Task LoadUninstallIfShownAsync()
    {
        if (_section == "Uninstall")
        {
            await Uninstall.LoadOnceAsync();
        }
    }

    // ---- winget ----

    public string WingetStatus { get => _wingetStatus; private set { _wingetStatus = value; Raise(); } }

    public Visibility WingetBusyVisibility => _checkingWinget ? Visibility.Visible : Visibility.Collapsed;

    private void SetCheckingWinget(bool checking)
    {
        _checkingWinget = checking;
        Raise(nameof(WingetBusyVisibility));
    }

    /// <summary>Checks winget and installs or updates it when missing or too old.</summary>
    private async Task CheckWingetAsync()
    {
        SetCheckingWinget(true);
        WingetStatus = "Checking winget...";

        try
        {
            string? version = await WingetService.GetVersionAsync();

            if (version is null || WingetService.IsTooOld(version))
            {
                WingetStatus = version is null
                    ? "winget not found: installing, this can take a few minutes..."
                    : "winget " + version + " is too old: updating...";

                (bool ok, string message) = await WingetService.InstallOrRepairAsync();
                version = await WingetService.GetVersionAsync();

                if (!ok || version is null)
                {
                    WingetReady = false;
                    WingetStatus = "winget not available.";
                    ShowMessage(
                        "winget installation failed",
                        message + "\nYou can install it from the Microsoft Store by searching for \"App Installer\".",
                        InfoBarSeverity.Error);
                    return;
                }
            }

            WingetReady = true;
            WingetStatus = "winget " + version + " present.";
        }
        finally
        {
            SetCheckingWinget(false);
        }
    }

    // ---- Message bar ----

    public string MessageTitle { get => _messageTitle; private set { _messageTitle = value; Raise(); } }

    public string Message { get => _message; set { _message = value; Raise(); } }

    public InfoBarSeverity Severity { get => _severity; private set { _severity = value; Raise(); } }

    public bool IsMessageOpen { get => _messageOpen; set { _messageOpen = value; Raise(); } }

    public void ShowMessage(string title, string message, InfoBarSeverity severity)
    {
        MessageTitle = title;
        Message = message;
        Severity = severity;
        IsMessageOpen = true;
    }

    /// <summary>False with a message if winget is not available.</summary>
    public bool RequireWinget(string message)
    {
        if (WingetReady)
        {
            return true;
        }

        ShowMessage("winget not available", message, InfoBarSeverity.Warning);
        return false;
    }
}
