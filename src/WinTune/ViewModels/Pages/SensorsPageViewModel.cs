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

/// <summary>Sensors page: live readings grouped by component, the PawnIO driver and snapshots to compare.</summary>
public sealed partial class SensorsPageViewModel : PageViewModel
{
    private const string DriverId = "namazso.PawnIO";

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };

    private List<HardwareReading> _data = new();
    private string _signature = "";
    private bool _reading;
    private bool _busy;
    private bool _loadingVisible = true;

    private string _filter = "All";
    private bool _driverMissing;
    private string _driverMessage = "";
    private List<SensorSnapshot> _snapshots = new();
    private SensorSnapshot? _selectedSnapshot;
    private string _compareTitle = "";

    public SensorsPageViewModel()
    {
        _timer.Tick += async (_, _) => await ReadAsync();
        RefreshSnapshots();
    }

    public ObservableCollection<SensorGroupViewModel> Groups { get; } = new();

    public ObservableCollection<ComparisonRowViewModel> Comparison { get; } = new();

    public IReadOnlyList<TextChoice> Filters { get; } = new[]
    {
        new TextChoice("Everything", "All"),
        new TextChoice("Temperatures", "Temperature"),
        new TextChoice("Load", "Load"),
        new TextChoice("Clocks", "Clock"),
        new TextChoice("Power", "Power"),
        new TextChoice("Fans", "Fan"),
        new TextChoice("Voltages", "Voltage"),
        new TextChoice("Memory", "Data"),
    };

    /// <summary>Kind of sensor shown ("All" or a <see cref="SensorKind"/> name).</summary>
    public string Filter
    {
        get => _filter;
        set
        {
            if (string.IsNullOrEmpty(value) || value == _filter)
            {
                return;
            }

            _filter = value;
            Raise();
            Apply();
        }
    }

    public Visibility LoadingVisibility => _loadingVisible ? Visibility.Visible : Visibility.Collapsed;

    public Visibility DriverVisibility => _driverMissing ? Visibility.Visible : Visibility.Collapsed;

    public string DriverMessage { get => _driverMessage; private set { _driverMessage = value; Raise(); } }

    public bool IsIdle => !_busy;

    private void SetLoadingVisible(bool visible)
    {
        _loadingVisible = visible;
        Raise(nameof(LoadingVisibility));
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        Raise(nameof(IsIdle));
    }

    public async Task ActivateAsync()
    {
        _timer.Start();
        await ReadAsync();
    }

    public void Deactivate() => _timer.Stop();

    // ---------- Reading ----------

    private async Task ReadAsync()
    {
        // With the window minimized or hidden in the notification area the sensors are not read: nobody is looking at them.
        if (_reading || _busy
            || Application.Current?.MainWindow is Window { } main && (main.WindowState == WindowState.Minimized || !main.IsVisible))
        {
            return;
        }

        _reading = true;

        try
        {
            _data = await Task.Run(SensorService.Read);
            Apply();
            UpdateDriverPanel();
        }
        catch (Exception ex)
        {
            ShowMessage("Reading the sensors failed", ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            SetLoadingVisible(false);
            _reading = false;
        }
    }

    private SensorKind? SelectedKind() =>
        Enum.TryParse(_filter, out SensorKind kind) ? kind : null;

    // "Memory" in the filter also includes the values in MB (graphics card memory).
    private static bool Matches(SensorKind? filter, SensorKind kind) =>
        filter is null
        || kind == filter
        || (filter == SensorKind.Data && kind == SensorKind.SmallData);

    private void Apply()
    {
        SensorKind? filter = SelectedKind();

        var shown = _data
            .Select(h => (Hardware: h, Sensors: h.Sensors.Where(s => Matches(filter, s.Kind)).ToList()))
            .Where(x => x.Sensors.Count > 0)
            .ToList();

        string signature = string.Join("|", shown.SelectMany(x => x.Sensors.Select(s => s.Key)));

        if (signature != _signature || Groups.Count != shown.Count)
        {
            Groups.Clear();
            foreach (var (hardware, sensors) in shown)
            {
                Groups.Add(new SensorGroupViewModel(
                    hardware.Name,
                    hardware.TypeLabel,
                    sensors.Select(s => new SensorRowViewModel(s)).ToList()));
            }

            _signature = signature;
            return;
        }

        // Same sensors as before: only the values are updated, so the list does not flicker.
        for (int i = 0; i < shown.Count; i++)
        {
            List<SensorReading> sensors = shown[i].Sensors;
            List<SensorRowViewModel> rows = Groups[i].Rows;

            for (int j = 0; j < sensors.Count && j < rows.Count; j++)
            {
                rows[j].Update(sensors[j]);
            }
        }
    }

    // ---------- Driver ----------

    private void UpdateDriverPanel()
    {
        _driverMissing = _data.Count == 0 || SensorService.FindCpuTemperature(_data) is null;
        Raise(nameof(DriverVisibility));

        if (!_driverMissing)
        {
            return;
        }

        string? error = SensorService.OpenError;
        DriverMessage = _data.Count == 0
            ? "No sensor could be read." + (error is null ? "" : " " + error)
            : "The CPU temperature is not available. CPU, RAM and motherboard sensors need the PawnIO driver, which is a signed driver also used by LibreHardwareMonitor. The other sensors work without it.";
    }

    [RelayCommand]
    private async Task InstallDriverAsync()
    {
        bool confirmed = await Dialogs.ConfirmAsync(
            "Install the PawnIO driver",
            "PawnIO is a signed kernel driver that lets programs read CPU, RAM and motherboard sensors.\n\n"
            + "WinTune installs it with winget (" + DriverId + "). Some anti-cheat systems may not like drivers of this kind: you can uninstall it from Windows settings if you do not need the sensors.",
            "Install");

        if (!confirmed)
        {
            return;
        }

        SetBusy(true);
        SetLoadingVisible(true);

        try
        {
            (bool ok, string message) = await WingetService.InstallAsync(DriverId);

            if (ok)
            {
                await Task.Run(SensorService.Reset);
                ShowMessage("PawnIO installed", "Sensors reloaded.", InfoBarSeverity.Success);
            }
            else
            {
                ShowMessage("Installing PawnIO failed", message, InfoBarSeverity.Error);
            }
        }
        finally
        {
            SetBusy(false);
        }

        await ReadAsync();
    }

    [RelayCommand]
    private async Task ReloadAsync()
    {
        SetLoadingVisible(true);
        await Task.Run(SensorService.Reset);
        await ReadAsync();
    }

    // ---------- Snapshots ----------

    public List<SensorSnapshot> Snapshots { get => _snapshots; private set { _snapshots = value; Raise(); } }

    public SensorSnapshot? SelectedSnapshot { get => _selectedSnapshot; set { _selectedSnapshot = value; Raise(); } }

    public string CompareTitle { get => _compareTitle; private set { _compareTitle = value; Raise(); } }

    public Visibility CompareVisibility => Comparison.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    private void RefreshSnapshots(string? selectPath = null)
    {
        List<SensorSnapshot> snapshots = SnapshotService.List();
        Snapshots = snapshots;
        SelectedSnapshot = snapshots.FirstOrDefault(s => s.FilePath == selectPath) ?? snapshots.FirstOrDefault();
    }

    private void ClearComparison()
    {
        Comparison.Clear();
        Raise(nameof(CompareVisibility));
    }

    [RelayCommand]
    private async Task SaveSnapshotAsync()
    {
        if (_data.Count == 0)
        {
            ShowMessage("Nothing to save", "No sensor values have been read yet.", InfoBarSeverity.Informational);
            return;
        }

        string? name = await Dialogs.PromptAsync(
            "Save snapshot",
            "Name of the snapshot (for example: before the changes).",
            "Before changes");

        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        try
        {
            SensorSnapshot snapshot = SnapshotService.Save(name.Trim(), _data);
            RefreshSnapshots(snapshot.FilePath);
            ShowMessage("Snapshot saved", snapshot.Label, InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ShowMessage("Saving the snapshot failed", ex.Message, InfoBarSeverity.Error);
        }
    }

    [RelayCommand]
    private void Compare()
    {
        if (_selectedSnapshot is not SensorSnapshot snapshot)
        {
            ShowMessage("No snapshot selected", "Save a snapshot first, then pick it from the list.", InfoBarSeverity.Informational);
            return;
        }

        Comparison.Clear();
        foreach (SnapshotComparison row in SnapshotService.Compare(snapshot, _data))
        {
            Comparison.Add(new ComparisonRowViewModel(row));
        }

        CompareTitle = "Compared with: " + snapshot.Label;
        Raise(nameof(CompareVisibility));

        if (Comparison.Count == 0)
        {
            ShowMessage("Nothing to compare", "The snapshot and the current readings have no sensor in common.", InfoBarSeverity.Informational);
        }
    }

    [RelayCommand]
    private async Task DeleteSnapshotAsync()
    {
        if (_selectedSnapshot is not SensorSnapshot snapshot)
        {
            return;
        }

        if (!await Dialogs.ConfirmAsync("Delete snapshot", "Delete \"" + snapshot.Name + "\"?", "Delete"))
        {
            return;
        }

        try
        {
            SnapshotService.Delete(snapshot);
            ClearComparison();
            RefreshSnapshots();
        }
        catch (Exception ex)
        {
            ShowMessage("Deleting the snapshot failed", ex.Message, InfoBarSeverity.Error);
        }
    }
}
