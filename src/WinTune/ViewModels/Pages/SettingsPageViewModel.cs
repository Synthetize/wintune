using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.Input;
using WinTune.Core;
using WinTune.Views;
using Wpf.Ui.Controls;

namespace WinTune.ViewModels;

/// <summary>Settings of WinTune itself: theme, startup, background, updates.</summary>
public sealed partial class SettingsPageViewModel : PageViewModel
{
    private ReleaseInfo? _release;
    private bool _selfUpdateBusy;
    private bool _loading;

    private string _theme = "System";
    private bool _startWithWindows;
    private bool _hideOnClose;
    private bool _checkSelfUpdates;
    private string _selfUpdateStatus = "Not checked yet.";

    public IReadOnlyList<TextChoice> Themes { get; } = new[]
    {
        new TextChoice("Use Windows setting", "System"),
        new TextChoice("Light", "Light"),
        new TextChoice("Dark", "Dark"),
    };

    public string Version => "WinTune " + SelfUpdateService.CurrentVersion;

    public string DataFolder => ProfileService.DataFolder;

    public async Task LoadAsync()
    {
        _loading = true;
        try
        {
            Theme = AppSettings.Current.Theme;
            HideOnClose = AppSettings.Current.HideOnClose;
            CheckSelfUpdates = AppSettings.Current.CheckSelfUpdates;
        }
        finally
        {
            _loading = false;
        }

        try
        {
            bool startup = await Task.Run(() => BackgroundUpdates.IsStartupEnabled);
            _startWithWindows = startup;
            Raise(nameof(StartWithWindows));
        }
        catch (Exception)
        {
            // State not readable: the switch stays off.
        }

        // Automatic check: only if turned on and not done in the last day.
        if (AppSettings.Current.CheckSelfUpdates
            && DateTime.Now - AppSettings.Current.LastSelfUpdateCheck > TimeSpan.FromDays(1)
            && _release is null)
        {
            await CheckSelfUpdateAsync(manual: false);
        }
    }

    // ---------- Appearance and startup ----------

    public string Theme
    {
        get => _theme;
        set
        {
            if (string.IsNullOrEmpty(value) || value == _theme)
            {
                return;
            }

            _theme = value;
            Raise();

            if (_loading)
            {
                return;
            }

            AppSettings.Current.Theme = value;
            AppSettings.Current.Save();
            if (Application.Current.MainWindow is Window main)
            {
                ThemeService.Apply(main);
            }
        }
    }

    public bool StartWithWindows
    {
        get => _startWithWindows;
        set
        {
            if (value == _startWithWindows)
            {
                return;
            }

            _startWithWindows = value;
            Raise();
            _ = ApplyStartupAsync(value);
        }
    }

    private async Task ApplyStartupAsync(bool enable)
    {
        try
        {
            await Task.Run(() => BackgroundUpdates.SetStartup(enable));
        }
        catch (Exception ex)
        {
            _startWithWindows = !enable;
            Raise(nameof(StartWithWindows));
            ShowMessage("Change failed", ex.Message, InfoBarSeverity.Error);
        }
    }

    public bool HideOnClose
    {
        get => _hideOnClose;
        set
        {
            if (value == _hideOnClose)
            {
                return;
            }

            _hideOnClose = value;
            Raise();

            if (_loading)
            {
                return;
            }

            try
            {
                AppSettings.Current.HideOnClose = value;
                AppSettings.Current.Save();

                if (value)
                {
                    TrayService.Enable();
                }
                else
                {
                    TrayService.Disable();
                }
            }
            catch (Exception ex)
            {
                _hideOnClose = !value;
                Raise();
                ShowMessage("Change failed", ex.Message, InfoBarSeverity.Error);
            }
        }
    }

    // ---------- WinTune updates (GitHub releases) ----------

    public bool CheckSelfUpdates
    {
        get => _checkSelfUpdates;
        set
        {
            if (value == _checkSelfUpdates)
            {
                return;
            }

            _checkSelfUpdates = value;
            Raise();

            if (_loading)
            {
                return;
            }

            AppSettings.Current.CheckSelfUpdates = value;
            AppSettings.Current.Save();

            if (value)
            {
                _ = CheckSelfUpdateAsync(manual: false);
            }
        }
    }

    public string SelfUpdateStatus { get => _selfUpdateStatus; private set { _selfUpdateStatus = value; Raise(); } }

    public bool SelfUpdateIdle => !_selfUpdateBusy;

    public Visibility SelfUpdateBusyVisibility => _selfUpdateBusy ? Visibility.Visible : Visibility.Collapsed;

    public Visibility InstallVisibility => _release is null ? Visibility.Collapsed : Visibility.Visible;

    public Visibility ReleaseNotesVisibility => _release is { PageUrl.Length: > 0 } ? Visibility.Visible : Visibility.Collapsed;

    private void SetSelfUpdateBusy(bool busy)
    {
        _selfUpdateBusy = busy;
        Raise(nameof(SelfUpdateIdle));
        Raise(nameof(SelfUpdateBusyVisibility));
    }

    private void SetRelease(ReleaseInfo? release)
    {
        _release = release;
        Raise(nameof(InstallVisibility));
        Raise(nameof(ReleaseNotesVisibility));
    }

    [RelayCommand]
    private async Task CheckNowAsync() => await CheckSelfUpdateAsync(manual: true);

    private async Task CheckSelfUpdateAsync(bool manual)
    {
        if (_selfUpdateBusy)
        {
            return;
        }

        SetSelfUpdateBusy(true);
        SelfUpdateStatus = "Checking GitHub...";

        try
        {
            ReleaseInfo? release = await SelfUpdateService.GetLatestAsync();
            AppSettings.Current.LastSelfUpdateCheck = DateTime.Now;
            AppSettings.Current.Save();

            if (release is not null && SelfUpdateService.IsNewer(release))
            {
                SetRelease(release);
                SelfUpdateStatus = "New release available: " + release.Tag + ".";
            }
            else
            {
                SetRelease(null);
                SelfUpdateStatus = release is null ? "No release found on GitHub." : "WinTune is up to date.";
            }
        }
        catch (Exception ex)
        {
            SelfUpdateStatus = manual || AppSettings.Current.CheckSelfUpdates
                ? "Could not check for updates: " + ex.Message
                : "Not checked yet.";
        }
        finally
        {
            SetSelfUpdateBusy(false);
        }
    }

    [RelayCommand]
    private void ReleaseNotes()
    {
        if (_release is { PageUrl.Length: > 0 })
        {
            OpenUrl(_release.PageUrl);
        }
    }

    [RelayCommand]
    private async Task InstallUpdateAsync()
    {
        if (_release is null || _selfUpdateBusy)
        {
            return;
        }

        bool confirmed = await Dialogs.ConfirmAsync(
            "Install WinTune " + _release.Tag + "?",
            "WinTune downloads the new version, checks it and restarts. Anything you are doing in WinTune is closed.",
            "Install");

        if (!confirmed)
        {
            return;
        }

        SetSelfUpdateBusy(true);
        SelfUpdateStatus = "Downloading " + _release.Tag + "...";

        string? error = await SelfUpdateService.InstallAsync(_release);

        // On success the program restarts and this code does not matter any more.
        if (error is not null)
        {
            SelfUpdateStatus = error;
            SetSelfUpdateBusy(false);
        }
    }

    // ---------- About ----------

    [RelayCommand]
    private void OpenDataFolder()
    {
        try
        {
            Directory.CreateDirectory(ProfileService.DataFolder);
            Process.Start(new ProcessStartInfo(ProfileService.DataFolder) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            ShowMessage("Could not open the folder", ex.Message, InfoBarSeverity.Error);
        }
    }

    [RelayCommand]
    private void OpenGitHub() => OpenUrl("https://github.com/" + SelfUpdateService.Repository);

    private void OpenUrl(string url)
    {
        try
        {
            UrlUtil.Open(url);
        }
        catch (Exception ex)
        {
            ShowMessage("Could not open the link", ex.Message, InfoBarSeverity.Error);
        }
    }
}
