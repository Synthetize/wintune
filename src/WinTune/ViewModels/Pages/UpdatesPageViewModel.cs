using System;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.Input;
using WinTune.Core;
using WinTune.Views;
using Wpf.Ui.Controls;

namespace WinTune.ViewModels;

/// <summary>Windows Update page: the update mode with an optional expiry, and the state of automatic drivers.</summary>
public sealed partial class UpdatesPageViewModel : PageViewModel
{
    private UpdateMode _mode = UpdateMode.Enabled;
    private string _state = "";
    private string _driverState = "";

    public UpdatesPageViewModel()
    {
        Duration = new DurationChoiceViewModel(
            new[]
            {
                DurationChoiceViewModel.Week,
                DurationChoiceViewModel.TwoWeeks,
                DurationChoiceViewModel.Months(1),
                DurationChoiceViewModel.Months(2),
                DurationChoiceViewModel.Months(3),
                DurationChoiceViewModel.UntilDate,
                DurationChoiceViewModel.NoExpiry,
            },
            "1");
        UpdateDurationState();
    }

    public DurationChoiceViewModel Duration { get; }

    public string State { get => _state; private set { _state = value; Raise(); } }

    public string DriverState { get => _driverState; private set { _driverState = value; Raise(); } }

    // One property per radio button: two-way bindings on a shared enum.
    public bool IsEnabledMode { get => _mode == UpdateMode.Enabled; set => SetMode(value, UpdateMode.Enabled); }

    public bool IsNotifyOnlyMode { get => _mode == UpdateMode.NotifyOnly; set => SetMode(value, UpdateMode.NotifyOnly); }

    public bool IsPausedMode { get => _mode == UpdateMode.Paused; set => SetMode(value, UpdateMode.Paused); }

    public bool IsDisabledMode { get => _mode == UpdateMode.Disabled; set => SetMode(value, UpdateMode.Disabled); }

    private void SetMode(bool isChecked, UpdateMode mode)
    {
        if (!isChecked || _mode == mode)
        {
            return;
        }

        _mode = mode;
        Raise(nameof(IsEnabledMode));
        Raise(nameof(IsNotifyOnlyMode));
        Raise(nameof(IsPausedMode));
        Raise(nameof(IsDisabledMode));
        UpdateDurationState();
    }

    /// <summary>The duration is only used for "Paused" and "Disabled".</summary>
    private void UpdateDurationState() =>
        Duration.IsEnabled = _mode is UpdateMode.Paused or UpdateMode.Disabled;

    public void Load()
    {
        try
        {
            // If the expiry has passed and the scheduled task did not run, the updates are turned back on here.
            WindowsUpdateService.EnforceExpiry();
        }
        catch
        {
            // The state shown below will tell the real situation anyway.
        }

        RefreshState(selectCurrentMode: true);
    }

    private void RefreshState(bool selectCurrentMode)
    {
        try
        {
            UpdateMode mode = WindowsUpdateService.CurrentMode;
            State = "Current state: " + WindowsUpdateService.Describe() + ".";

            if (selectCurrentMode)
            {
                SetMode(true, mode);
            }
        }
        catch (Exception ex)
        {
            State = "State could not be read: " + ex.Message;
        }

        try
        {
            DateTime? until = DriverUpdateService.BlockedUntil;
            DriverState = !DriverUpdateService.IsBlocked
                ? "Enabled: Windows Update also installs and updates drivers."
                : until.HasValue
                    ? "Disabled until " + until.Value.ToString("dd/MM/yyyy") + "."
                    : "Disabled with no expiry.";
        }
        catch
        {
            DriverState = "";
        }
    }

    [RelayCommand]
    private async Task ApplyAsync()
    {
        UpdateMode mode = _mode;
        DateTime? until = null;

        if (mode is UpdateMode.Paused or UpdateMode.Disabled)
        {
            if (!Duration.TryResolve(out until, out string error))
            {
                ShowMessage("Invalid duration", error, InfoBarSeverity.Warning);
                return;
            }

            if (mode == UpdateMode.Paused && !until.HasValue)
            {
                ShowMessage("Duration missing", "For the pause, pick a duration or a date.", InfoBarSeverity.Warning);
                return;
            }
        }

        if (mode == UpdateMode.Disabled)
        {
            bool confirmed = await Dialogs.ConfirmAsync(
                "Turn off updates?",
                (until.HasValue
                    ? "Windows will not receive updates until " + until.Value.ToString("dd/MM/yyyy") + "."
                    : "Windows will not receive updates until you change mode.")
                + "\n\nWithout updates you also miss security fixes. Windows may also turn the service back on by itself.",
                "Turn off");

            if (!confirmed)
            {
                return;
            }
        }

        try
        {
            WindowsUpdateService.Apply(mode, until);
            RefreshState(selectCurrentMode: true);
            ShowMessage("Mode applied", WindowsUpdateService.Describe() + ".", InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            RefreshState(selectCurrentMode: false);
            ShowMessage("Change failed", ex.Message, InfoBarSeverity.Error);
        }
    }

    [RelayCommand]
    private void OpenDrivers()
    {
        if (Application.Current.MainWindow is MainWindow main)
        {
            main.NavigateTo(typeof(Views.Pages.DriverPage));
        }
    }
}
