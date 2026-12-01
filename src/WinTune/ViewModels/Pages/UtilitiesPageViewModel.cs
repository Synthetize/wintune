using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using WinTune.Core;
using WinTune.Views;
using Wpf.Ui.Controls;

namespace WinTune.ViewModels;

/// <summary>Utilities shown on Home: timed shutdown and disk cleanup.</summary>
public sealed partial class UtilitiesPageViewModel : PageViewModel
{
    private readonly DispatcherTimer _countdownTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _measuredOnce;

    private string _time = "1h";
    private string _timePreview = "";
    private int _actionIndex;
    private string _countdown = "No shutdown scheduled.";
    private bool _cleanupBusy;
    private string _cleanupStatus = "";

    public UtilitiesPageViewModel()
    {
        _countdownTimer.Tick += (_, _) => UpdateCountdown();

        foreach (CleanupTarget target in CleanupService.Targets)
        {
            // The recycle bin starts unticked: its content cannot be recovered.
            Cleanup.Add(new CleanupRowViewModel(target, target.Id != CleanupService.RecycleBin));
        }

        UpdatePreview();
    }

    public ObservableCollection<CleanupRowViewModel> Cleanup { get; } = new();

    public async Task ActivateAsync()
    {
        _countdownTimer.Start();
        UpdateCountdown();

        if (!_measuredOnce)
        {
            _measuredOnce = true;
            await MeasureAsync();
        }
    }

    public void Deactivate() => _countdownTimer.Stop();

    // ---------- Timed shutdown ----------

    /// <summary>Delay typed by the user: 90, 45m, 2h, 2h30, 1:30 or "at 03:30".</summary>
    public string Time
    {
        get => _time;
        set
        {
            _time = value ?? "";
            Raise();
            UpdatePreview();
        }
    }

    public string TimePreview { get => _timePreview; private set { _timePreview = value; Raise(); } }

    /// <summary>0 = shut down, 1 = restart, 2 = sleep.</summary>
    public int ActionIndex { get => _actionIndex; set { _actionIndex = value; Raise(); } }

    public string Countdown { get => _countdown; private set { _countdown = value; Raise(); } }

    private void UpdatePreview()
    {
        TimePreview = ShutdownService.TryParseDelay(_time, out int minutes, out string error)
            ? "In " + ShutdownService.FormatMinutes(minutes) + ", at " + DateTime.Now.AddMinutes(minutes).ToString("ddd HH:mm")
            : error;
    }

    [RelayCommand]
    private void Preset(string? delay)
    {
        if (!string.IsNullOrEmpty(delay))
        {
            Time = delay;
        }
    }

    [RelayCommand]
    private void StartShutdown()
    {
        if (!ShutdownService.TryParseDelay(_time, out int minutes, out string error))
        {
            ShowMessage("Invalid time", error, InfoBarSeverity.Warning);
            return;
        }

        var action = (ShutdownAction)Math.Max(0, _actionIndex);

        try
        {
            ShutdownService.Schedule(action, minutes);
            HideMessage();
        }
        catch (Exception ex)
        {
            ShowMessage("Scheduling failed", ex.Message, InfoBarSeverity.Error);
        }

        UpdateCountdown();
    }

    [RelayCommand]
    private void CancelShutdown()
    {
        ShutdownService.Cancel();
        UpdateCountdown();
        ShowMessage("Shutdown cancelled", "", InfoBarSeverity.Success);
    }

    private void UpdateCountdown()
    {
        DateTime? target = ShutdownService.Target;
        ShutdownAction? action = ShutdownService.PendingAction;

        if (target is null || action is null)
        {
            Countdown = "No shutdown scheduled.";
            return;
        }

        TimeSpan remaining = target.Value - DateTime.Now;
        if (remaining <= TimeSpan.Zero)
        {
            ShutdownService.Clear();
            Countdown = "No shutdown scheduled.";
            return;
        }

        string label = action.Value switch
        {
            ShutdownAction.Restart => "Restart",
            ShutdownAction.Sleep => "Sleep",
            _ => "Shutdown",
        };

        string time = remaining.TotalHours >= 1
            ? $"{(int)remaining.TotalHours}:{remaining.Minutes:00}:{remaining.Seconds:00}"
            : $"{remaining.Minutes:00}:{remaining.Seconds:00}";

        Countdown = $"{label} in {time} (at {target.Value:HH:mm})";
    }

    // ---------- Disk cleanup ----------

    public bool CleanupIdle => !_cleanupBusy;

    public Visibility CleanupBusyVisibility => _cleanupBusy ? Visibility.Visible : Visibility.Collapsed;

    public string CleanupStatus { get => _cleanupStatus; private set { _cleanupStatus = value; Raise(); } }

    private void SetCleanupBusy(bool busy, string status)
    {
        _cleanupBusy = busy;
        CleanupStatus = status;
        Raise(nameof(CleanupIdle));
        Raise(nameof(CleanupBusyVisibility));
    }

    [RelayCommand]
    private async Task MeasureAsync()
    {
        SetCleanupBusy(true, "Calculating space...");
        long total = 0;

        try
        {
            foreach (CleanupRowViewModel row in Cleanup)
            {
                long size = await CleanupService.MeasureAsync(row.Target.Id);
                row.SizeText = CleanupService.FormatSize(size);
                total += size;
            }

            SetCleanupBusy(false, "Total: " + CleanupService.FormatSize(total));
        }
        catch (Exception ex)
        {
            SetCleanupBusy(false, "Calculation failed: " + ex.Message);
        }
    }

    [RelayCommand]
    private async Task CleanAsync()
    {
        List<CleanupRowViewModel> targets = Cleanup.Where(c => c.IsSelected).ToList();
        if (targets.Count == 0)
        {
            ShowMessage("Nothing to clean", "Tick at least one item.", InfoBarSeverity.Informational);
            return;
        }

        bool confirmed = await Dialogs.ConfirmAsync(
            "Delete these files?",
            string.Join("\n", targets.Select(t => "•  " + t.Name)) + "\n\nDeleted files cannot be recovered.",
            "Clean");

        if (!confirmed)
        {
            return;
        }

        long freed = 0;
        SetCleanupBusy(true, "Cleaning...");

        try
        {
            foreach (CleanupRowViewModel row in targets)
            {
                freed += await CleanupService.CleanAsync(row.Target.Id);
            }

            TweakEngine.LogChange("cleanup.disk", string.Join(", ", targets.Select(t => t.Target.Id)), CleanupService.FormatSize(freed) + " freed");
            ShowMessage("Cleanup completed", CleanupService.FormatSize(freed) + " freed.", InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ShowMessage("Cleanup failed", ex.Message, InfoBarSeverity.Error);
        }

        await MeasureAsync();
    }
}
