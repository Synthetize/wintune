using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.Input;
using WinTune.Core;

namespace WinTune.ViewModels;

/// <summary>The Mouse page: the Logitech devices found and the macro editor.</summary>
public sealed partial class LogitechPageViewModel : ObservableObject
{
    private string _scanStatus = "";
    private bool _scanning;
    private bool _scanned;

    public LogitechPageViewModel()
    {
        Macro.Reload();
        Macro.MacrosChanged += () =>
        {
            foreach (LogitechRowViewModel row in Rows)
            {
                row.RefreshMacros();
            }
        };

        // Device settings imported from a profile: the mice are read again the next time the page opens.
        SettingsTransfer.DevicesImported += () => _stale = true;

        // When an app starts or closes and the software profile changes, the cards show it.
        MouseProfileService.ActiveChanged += () => Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            foreach (LogitechRowViewModel row in Rows)
            {
                row.RefreshActive();
                if (row.Device.SoftwareMode == true && row.IsEditingActive)
                {
                    row.ReloadValues();
                }
            }
        });
    }

    public ObservableCollection<LogitechRowViewModel> Rows { get; } = new();

    /// <summary>The macro editor, shared with the Keyboard page.</summary>
    public MacroEditorViewModel Macro => MacroEditorViewModel.Shared;

    public string ScanStatus
    {
        get => _scanStatus;
        private set
        {
            _scanStatus = value;
            Raise();
        }
    }

    public Visibility ScanningVisibility => _scanning ? Visibility.Visible : Visibility.Collapsed;

    // The window came back from the notification area while another page was open: search again when this page opens.
    private bool _stale;

    /// <summary>The first time the page opens the devices are searched (and again after the window comes back from the notification area).</summary>
    public async Task EnsureScannedAsync()
    {
        if (!_scanned || _stale)
        {
            _scanned = true;
            _stale = false;
            await ScanAsync();
        }
    }

    /// <summary>The window came back from the notification area: search again if visible, otherwise the next time the page opens.</summary>
    public async Task OnWindowReshownAsync(bool visible)
    {
        if (!visible)
        {
            _stale = true;
            return;
        }

        await ScanAsync();
    }

    /// <summary>
    /// Searches the devices. The cards already shown stay on screen during the search
    /// and are replaced when it ends, so coming back to the page does not show an empty list.
    /// </summary>
    [RelayCommand]
    private async Task ScanAsync()
    {
        if (_scanning)
        {
            return;
        }

        _scanning = true;
        Raise(nameof(ScanningVisibility));

        bool quiet = Rows.Count > 0;
        if (!quiet)
        {
            ScanStatus = "Searching for Logitech devices...";
        }

        try
        {
            List<LogitechDevice> devices = await LogitechService.ScanAsync();
            Rows.Clear();
            foreach (LogitechDevice device in devices)
            {
                var row = new LogitechRowViewModel(device);
                Rows.Add(row);
                row.ShowEditing();
                row.RefreshActive();
                _ = row.LoadButtonsAsync();
            }

            ScanStatus = devices.Count == 0
                ? "No Logitech device answered. Check that the receiver is plugged in, the mouse is on (move it), and that G HUB or Options+ are closed."
                : devices.Count + (devices.Count == 1 ? " device found." : " devices found.");
        }
        catch (Exception ex)
        {
            ScanStatus = "Search failed: " + ex.Message;
        }
        finally
        {
            _scanning = false;
            Raise(nameof(ScanningVisibility));
        }
    }
}
