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

    public MacroEditorViewModel Macro { get; } = new();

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

    /// <summary>The first time the page opens the devices are searched.</summary>
    public async Task EnsureScannedAsync()
    {
        if (!_scanned)
        {
            _scanned = true;
            await ScanAsync();
        }
    }

    [RelayCommand]
    private async Task ScanAsync()
    {
        if (_scanning)
        {
            return;
        }

        _scanning = true;
        Raise(nameof(ScanningVisibility));
        ScanStatus = "Searching for Logitech devices...";
        Rows.Clear();

        try
        {
            List<LogitechDevice> devices = await LogitechService.ScanAsync();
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
