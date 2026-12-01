using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.Input;
using WinTune.Core;
using Wpf.Ui.Controls;

namespace WinTune.ViewModels;

/// <summary>One button of a filter row: label, value and whether it is the active one.</summary>
public sealed class FilterOption : ObservableObject
{
    private bool _isSelected;

    public FilterOption(string label, string? value, bool isSelected)
    {
        Label = label;
        Value = value;
        _isSelected = isSelected;
    }

    public string Label { get; }

    public string? Value { get; }

    public bool IsSelected { get => _isSelected; set { _isSelected = value; Raise(); } }
}

/// <summary>Diagnostics page: crash and instability events, blue screen dumps and Windows repair tools.</summary>
public sealed partial class DiagnosticsPageViewModel : PageViewModel
{
    private const int MaxRows = 400;

    private List<SystemEvent> _events = new();
    private string? _category;
    private bool _loaded;
    private bool _loading;
    private int _days = 30;

    private List<SummaryTile> _summary = new();
    private List<FilterOption> _filters = new();
    private List<EventRowViewModel> _rows = new();
    private string _eventsStatus = "Reading events...";
    private string _minidumpText = "";
    private bool _hasMinidumps;

    public IReadOnlyList<NumberChoice> Periods { get; } = new[]
    {
        new NumberChoice("Last 7 days", 7),
        new NumberChoice("Last 30 days", 30),
        new NumberChoice("Last 90 days", 90),
    };

    /// <summary>Days of events to read; changing it reads them again.</summary>
    public int Days
    {
        get => _days;
        set
        {
            if (value == _days || value <= 0)
            {
                return;
            }

            _days = value;
            Raise();

            if (_loaded)
            {
                _ = LoadEventsAsync();
            }
        }
    }

    public List<SummaryTile> Summary { get => _summary; private set { _summary = value; Raise(); } }

    public List<FilterOption> Filters { get => _filters; private set { _filters = value; Raise(); } }

    public List<EventRowViewModel> Rows { get => _rows; private set { _rows = value; Raise(); } }

    public string EventsStatus { get => _eventsStatus; private set { _eventsStatus = value; Raise(); } }

    public bool IsIdle => !_loading;

    public Visibility BusyVisibility => _loading ? Visibility.Visible : Visibility.Collapsed;

    public string MinidumpText { get => _minidumpText; private set { _minidumpText = value; Raise(); } }

    public bool HasMinidumps { get => _hasMinidumps; private set { _hasMinidumps = value; Raise(); } }

    public async Task ActivateAsync()
    {
        RefreshMinidumps();

        if (!_loaded)
        {
            _loaded = true;
            await LoadEventsAsync();
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        RefreshMinidumps();
        await LoadEventsAsync();
    }

    // ---------- Events ----------

    private void SetLoading(bool loading)
    {
        _loading = loading;
        Raise(nameof(IsIdle));
        Raise(nameof(BusyVisibility));
    }

    private async Task LoadEventsAsync()
    {
        if (_loading)
        {
            return;
        }

        SetLoading(true);
        EventsStatus = "Reading events...";

        try
        {
            _events = await EventLogService.ReadAsync(_days);
            BuildSummary();
            BuildFilters();
            ShowEvents();
            HideMessage();
        }
        catch (Exception ex)
        {
            ShowMessage("Reading events failed", ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            SetLoading(false);
        }
    }

    private int CountOf(Func<SystemEvent, bool> filter) => _events.Where(filter).Sum(e => e.Count);

    /// <summary>Highlighted numbers: the problems that matter most.</summary>
    private void BuildSummary()
    {
        int unexpected = CountOf(e => e.Source == "Kernel-Power 41" || e.Source == "EventLog 6008");
        int blueScreens = CountOf(e => e.Source == "WER-SystemErrorReporting 1001");
        int hardware = CountOf(e => e.Category == EventLogService.Hardware);
        int video = CountOf(e => e.Category == EventLogService.GraphicsCard);
        int disks = CountOf(e => e.Category == EventLogService.Disks);
        int apps = CountOf(e => e.Category == EventLogService.Applications);

        Summary = new List<SummaryTile>
        {
            new(unexpected.ToString(), "Unexpected shutdowns"),
            new(blueScreens.ToString(), "Blue screens"),
            new(hardware.ToString(), "Hardware errors"),
            new(video.ToString(), "Graphics card errors"),
            new(disks.ToString(), "Disk errors"),
            new(apps.ToString(), "Program crashes"),
        };
    }

    /// <summary>One button for each category that has events, plus "All".</summary>
    private void BuildFilters()
    {
        List<string> present = EventLogService.Categories.Where(c => _events.Any(e => e.Category == c)).ToList();
        if (_category != null && !present.Contains(_category))
        {
            _category = null;
        }

        var filters = new List<FilterOption> { new("All (" + _events.Count + ")", null, _category is null) };
        foreach (string category in present)
        {
            filters.Add(new FilterOption(category + " (" + _events.Count(e => e.Category == category) + ")", category, category == _category));
        }

        Filters = filters;
    }

    [RelayCommand]
    private void SelectFilter(FilterOption? option)
    {
        if (option is null)
        {
            return;
        }

        // Only one filter active at a time.
        foreach (FilterOption filter in _filters)
        {
            filter.IsSelected = ReferenceEquals(filter, option);
        }

        _category = option.Value;
        ShowEvents();
    }

    private void ShowEvents()
    {
        List<SystemEvent> filtered = _category is null
            ? _events
            : _events.Where(e => e.Category == _category).ToList();

        Rows = filtered.Take(MaxRows).Select(e => new EventRowViewModel(e)).ToList();

        if (filtered.Count == 0)
        {
            EventsStatus = _events.Count == 0
                ? "No crash or instability events in the chosen period."
                : "No events in this category.";
        }
        else if (filtered.Count > MaxRows)
        {
            EventsStatus = "Showing the " + MaxRows + " most recent events out of " + filtered.Count + ". Hover over a row for the full message.";
        }
        else
        {
            EventsStatus = filtered.Count + " events, newest first. Hover over a row for the full message.";
        }
    }

    // ---------- Blue screens and Windows tools ----------

    private void RefreshMinidumps()
    {
        (int count, DateTime? latest, string _) = EventLogService.GetMinidumps();

        HasMinidumps = count > 0;
        MinidumpText = count == 0
            ? "No blue screen dump files found."
            : count + " blue screen dump files"
                + (latest.HasValue ? ", the latest from " + latest.Value.ToString("dd/MM/yyyy HH:mm") + "." : ".");
    }

    [RelayCommand]
    private void OpenMinidumps()
    {
        (int _, DateTime? _, string folder) = EventLogService.GetMinidumps();
        Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "\"" + folder + "\"", false);
    }

    [RelayCommand]
    private void OpenReliability() => Start(ProcessRunner.SystemTool("perfmon.exe"), "/rel", true);

    [RelayCommand]
    private void OpenEventViewer() => Start(ProcessRunner.SystemTool("eventvwr.msc"), "", true);

    // ---------- System health ----------

    [RelayCommand]
    private void RunSfc() => Start(ProcessRunner.SystemTool("cmd.exe"), "/k sfc /scannow", true);

    [RelayCommand]
    private void RunDism() => Start(ProcessRunner.SystemTool("cmd.exe"), "/k DISM /Online /Cleanup-Image /RestoreHealth", true);

    private void Start(string fileName, string arguments, bool useShell)
    {
        try
        {
            Process.Start(new ProcessStartInfo(fileName, arguments) { UseShellExecute = useShell })?.Dispose();
        }
        catch (Exception ex)
        {
            ShowMessage("Could not start the tool", ex.Message, InfoBarSeverity.Error);
        }
    }
}
