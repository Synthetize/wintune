using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using WinTune.Core;

namespace WinTune.ViewModels;

/// <summary>A category with its optimizations, for the Optimizations page.</summary>
public sealed class TweakGroup
{
    public TweakGroup(string name, List<TweakViewModel> items)
    {
        Name = name;
        Items = items;
    }

    public string Name { get; }

    public List<TweakViewModel> Items { get; }
}

/// <summary>Common base of the tweak cards.</summary>
public abstract class TweakViewModel : INotifyPropertyChanged
{
    private bool _busy;

    protected TweakViewModel(Tweak tweak)
    {
        Tweak = tweak;
        IsSupported = tweak.IsAvailable;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Reports an error during a change to the page.</summary>
    public static event Action<string>? ErrorOccurred;

    /// <summary>
    /// Signals that an entry has been changed: some entries touch the same settings as others,
    /// so the page reads the state of all of them again.
    /// </summary>
    public static event Action? Changed;

    public Tweak Tweak { get; }

    public string Title => Tweak.Title;

    public string Description => Tweak.Description;

    /// <summary>False when the entry does not exist on this PC (for example a Windows 11 feature on Windows 10).</summary>
    public bool IsSupported { get; }

    /// <summary>A change is being applied: the control is disabled and a ring turns.</summary>
    public bool IsBusy
    {
        get => _busy;
        protected set
        {
            _busy = value;
            Raise();
            Raise(nameof(CanChange));
            Raise(nameof(BusyVisibility));
        }
    }

    public bool CanChange => IsSupported && !_busy;

    public Visibility BusyVisibility => _busy ? Visibility.Visible : Visibility.Collapsed;

    // ---- Badges ----

    public string RestartBadge =>
        Tweak.NeedsRestart ? "Restart required"
        : Tweak.NeedsExplorerRestart ? "Explorer restart"
        : "";

    public Visibility RestartVisibility => RestartBadge.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    public Visibility CautionVisibility => Tweak.Risk == TweakRisk.Caution ? Visibility.Visible : Visibility.Collapsed;

    public Visibility AdvancedVisibility => Tweak.Risk == TweakRisk.Advanced ? Visibility.Visible : Visibility.Collapsed;

    public Visibility UnsupportedVisibility => IsSupported ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Fluent icon of the category.</summary>
    public Wpf.Ui.Controls.IconElement Icon => new Wpf.Ui.Controls.SymbolIcon(Tweak.Category switch
    {
        TweakCatalog.Gaming => Wpf.Ui.Controls.SymbolRegular.Games24,
        TweakCatalog.Privacy => Wpf.Ui.Controls.SymbolRegular.EyeOff24,
        TweakCatalog.FileExplorer => Wpf.Ui.Controls.SymbolRegular.Folder24,
        TweakCatalog.Taskbar => Wpf.Ui.Controls.SymbolRegular.Window24,
        TweakCatalog.Appearance => Wpf.Ui.Controls.SymbolRegular.PaintBrush24,
        TweakCatalog.Power => Wpf.Ui.Controls.SymbolRegular.Flash24,
        TweakCatalog.Network => Wpf.Ui.Controls.SymbolRegular.Globe24,
        TweakCatalog.Browser => Wpf.Ui.Controls.SymbolRegular.Link24,
        TweakCatalog.ServicesSafe => Wpf.Ui.Controls.SymbolRegular.Wrench24,
        TweakCatalog.ServicesAggressive => Wpf.Ui.Controls.SymbolRegular.Warning24,
        _ => Wpf.Ui.Controls.SymbolRegular.Settings24,
    });

    // ---- Details (expanded card) ----

    public abstract string CurrentText { get; }

    public string RecommendedText => Tweak.Recommended is null ? "No recommendation" : Tweak.DisplayValue(Tweak.Recommended);

    public string EffectText =>
        Tweak.NeedsRestart ? "After restarting the PC"
        : Tweak.NeedsExplorerRestart ? "After restarting File Explorer (button at the top of the page)"
        : "Right away";

    public string RiskText => Tweak.Risk switch
    {
        TweakRisk.Advanced => "Advanced: it can break features that some programs need. Asks for confirmation.",
        TweakRisk.Caution => "Caution: something may stop working; turn it back off if it does.",
        _ => "Safe: easy to undo.",
    };

    public string AvailabilityText => !IsSupported
        ? "Not available on this PC" + (Tweak.Windows11Only ? " (Windows 11 only)." : " (the feature or service is missing).")
        : Tweak.Windows11Only ? "Windows 11" : "Windows 10 and 11";

    public string IdText => Tweak.Id;

    /// <summary>The current value differs from the recommended one.</summary>
    public bool DiffersFromRecommended =>
        Tweak.Recommended is not null && !string.Equals(TweakEngine.SafeRead(Tweak), Tweak.Recommended, StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads the state from the system again.</summary>
    public abstract void Refresh();

    public static TweakViewModel Create(Tweak tweak) => tweak switch
    {
        ToggleTweak toggle => new ToggleTweakViewModel(toggle),
        ChoiceTweak choice => new ChoiceTweakViewModel(choice),
        _ => throw new NotSupportedException("Unsupported tweak type: " + tweak.GetType().Name),
    };

    /// <summary>
    /// Applies a value off the user-interface thread. Delicate and advanced entries ask first;
    /// if the user backs out the control goes back as it was.
    /// </summary>
    protected async System.Threading.Tasks.Task ApplyAsync(string value)
    {
        string? question = Tweak.Confirm?.Invoke(value);
        if (question is null && Tweak.Risk == TweakRisk.Advanced)
        {
            question = "This is an advanced change: it can break features that some programs need. You can undo it here or from History & restore.";
        }

        if (question is not null && !await Views.Dialogs.ConfirmAsync(Title, question, "Apply"))
        {
            Refresh();
            return;
        }

        string? before = TweakEngine.SafeRead(Tweak);
        bool done = await RunAsync(value);
        if (done && before is not null && !string.Equals(before, value, StringComparison.OrdinalIgnoreCase))
        {
            // Short notice with Undo: puts back the value read before the change.
            Views.Notices.ShowUndo(Title, "Now: " + Tweak.DisplayValue(value) + ".", () => UndoAsync(before));
        }
    }

    private async System.Threading.Tasks.Task UndoAsync(string before)
    {
        if (!IsBusy)
        {
            await RunAsync(before);
        }
    }

    /// <summary>Writes the value off the user-interface thread. True if it worked.</summary>
    private async System.Threading.Tasks.Task<bool> RunAsync(string value)
    {
        bool ok = false;
        IsBusy = true;
        try
        {
            await System.Threading.Tasks.Task.Run(() => TweakEngine.Apply(Tweak, value));
            ok = true;
        }
        catch (Exception ex)
        {
            ReportError(ex);
        }
        finally
        {
            IsBusy = false;
        }

        Refresh();
        ReportChanged();
        return ok;
    }

    protected void Raise([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    protected void ReportError(Exception exception) =>
        ErrorOccurred?.Invoke(Title + ": " + exception.Message);

    protected static void ReportChanged() => Changed?.Invoke();
}

/// <summary>Card with a switch.</summary>
public sealed class ToggleTweakViewModel : TweakViewModel
{
    private readonly ToggleTweak _tweak;
    private bool _isOn;
    private bool _known;

    public ToggleTweakViewModel(ToggleTweak tweak)
        : base(tweak)
    {
        _tweak = tweak;
    }

    public bool IsOn
    {
        get => _isOn;
        set
        {
            if ((value == _isOn && _known) || IsBusy)
            {
                return;
            }

            _ = ApplyAsync(value ? "true" : "false");
        }
    }

    public bool IsKnownOn => _known && _isOn;

    public string StateText => !IsSupported ? "Not available" : !_known ? "Unknown" : _isOn ? _tweak.OnText : _tweak.OffText;

    public override string CurrentText => StateText;

    public override void Refresh()
    {
        if (!IsSupported)
        {
            _known = false;
        }
        else
        {
            try
            {
                _isOn = _tweak.Read();
                _known = true;
            }
            catch
            {
                _known = false;
            }
        }

        Raise(nameof(IsOn));
        Raise(nameof(StateText));
        Raise(nameof(CurrentText));
    }
}

/// <summary>Card with a drop-down list.</summary>
public sealed class ChoiceTweakViewModel : TweakViewModel
{
    private readonly ChoiceTweak _tweak;
    private ChoiceOption? _selected;
    private bool _loading;

    public ChoiceTweakViewModel(ChoiceTweak tweak)
        : base(tweak)
    {
        _tweak = tweak;
    }

    public ObservableCollection<ChoiceOption> Options { get; } = new();

    public ChoiceOption? Selected
    {
        get => _selected;
        set
        {
            if (_loading || value is null || value == _selected || IsBusy)
            {
                return;
            }

            _ = ApplyAsync(value.Key);
        }
    }

    public override string CurrentText => !IsSupported ? "Not available" : _selected?.Label ?? "Unknown";

    public override void Refresh()
    {
        if (!IsSupported)
        {
            Raise(nameof(CurrentText));
            return;
        }

        _loading = true;
        try
        {
            IReadOnlyList<ChoiceOption> options = _tweak.GetOptions();
            if (!options.SequenceEqual(Options))
            {
                Options.Clear();
                foreach (ChoiceOption option in options)
                {
                    Options.Add(option);
                }
            }

            string? current = _tweak.Read();
            _selected = Options.FirstOrDefault(o => string.Equals(o.Key, current, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            _selected = null;
        }
        finally
        {
            _loading = false;
        }

        Raise(nameof(Selected));
        Raise(nameof(CurrentText));
    }
}
