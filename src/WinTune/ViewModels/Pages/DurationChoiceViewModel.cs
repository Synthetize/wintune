using System;
using System.Collections.Generic;
using System.Windows;

namespace WinTune.ViewModels;

/// <summary>One choice of a duration box: label and code ("7d", "14d", "1".."3" months, "date", "none").</summary>
public sealed record DurationOption(string Label, string Code);

/// <summary>
/// A "Duration" box with an optional date: used for pausing Windows Update and blocking drivers.
/// </summary>
public sealed class DurationChoiceViewModel : ObservableObject
{
    private DurationOption? _selected;
    private DateTime? _date;
    private bool _isEnabled = true;

    public DurationChoiceViewModel(IReadOnlyList<DurationOption> options, string defaultCode)
    {
        Options = options;
        foreach (DurationOption option in options)
        {
            if (option.Code == defaultCode)
            {
                _selected = option;
            }
        }
    }

    public static DurationOption Week => new("1 week", "7d");

    public static DurationOption TwoWeeks => new("2 weeks", "14d");

    public static DurationOption Months(int count) => new(count == 1 ? "1 month" : count + " months", count.ToString());

    public static DurationOption UntilDate => new("Until a date", "date");

    public static DurationOption NoExpiry => new("No expiry", "none");

    public IReadOnlyList<DurationOption> Options { get; }

    public DurationOption? Selected
    {
        get => _selected;
        set
        {
            _selected = value;
            Raise();
            Raise(nameof(DateVisibility));
            Changed?.Invoke();
        }
    }

    public DateTime? Date { get => _date; set { _date = value; Raise(); } }

    /// <summary>False when the duration does not apply (for example Windows Update "Enabled").</summary>
    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            _isEnabled = value;
            Raise();
            Raise(nameof(LabelOpacity));
            Raise(nameof(DateVisibility));
        }
    }

    public double LabelOpacity => _isEnabled ? 1.0 : 0.5;

    public Visibility DateVisibility => _isEnabled && _selected?.Code == "date" ? Visibility.Visible : Visibility.Collapsed;

    public event Action? Changed;

    /// <summary>
    /// Chosen expiry date, or null for "No expiry". If the choice is not valid it returns false and explains why.
    /// </summary>
    public bool TryResolve(out DateTime? until, out string error)
    {
        until = null;
        error = "";

        switch (_selected?.Code)
        {
            case "none":
                return true;

            case "7d":
                until = DateTime.Today.AddDays(7);
                return true;

            case "14d":
                until = DateTime.Today.AddDays(14);
                return true;

            case "1":
            case "2":
            case "3":
                until = DateTime.Today.AddMonths(int.Parse(_selected.Code));
                return true;

            case "date":
                if (!_date.HasValue)
                {
                    error = "Pick a date.";
                    return false;
                }

                if (_date.Value.Date <= DateTime.Today)
                {
                    error = "The date must be after today.";
                    return false;
                }

                until = _date.Value.Date;
                return true;

            default:
                error = "Pick a duration.";
                return false;
        }
    }
}
