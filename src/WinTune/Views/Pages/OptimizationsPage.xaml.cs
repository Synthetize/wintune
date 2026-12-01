using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using WinTune.ViewModels;

namespace WinTune.Views.Pages;

/// <summary>
/// A page of optimizations; the logic is in <see cref="OptimizationsPageViewModel"/>.
/// Here only what needs the visual tree: highlighting a card chosen in the search.
/// </summary>
public partial class OptimizationsPage : Page
{
    private static readonly Dictionary<Type, OptimizationsPage> Instances = new();
    private static readonly Dictionary<Type, string> PendingHighlight = new();

    private readonly OptimizationsPageViewModel _vm;

    public OptimizationsPage()
        : this("Optimizations", null, null, true)
    {
    }

    /// <summary>A page with only some categories of the catalog (null: all of them).</summary>
    protected OptimizationsPage(string title, string? description, string[]? categories, bool showActions)
    {
        InitializeComponent();
        Title = title;
        _vm = new OptimizationsPageViewModel(title, description, categories, showActions);
        DataContext = _vm;
    }

    /// <summary>Shows an optimization on its page (from the search): now if the page is open, otherwise when it opens.</summary>
    public static void RequestHighlight(Type page, string tweakId)
    {
        PendingHighlight[page] = tweakId;
        if (Instances.TryGetValue(page, out OptimizationsPage? open) && open.IsLoaded)
        {
            open.HighlightPending();
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Instances[GetType()] = this;
        _vm.Activate();
        HighlightPending();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => _vm.Deactivate();

    private void HighlightPending()
    {
        if (!PendingHighlight.Remove(GetType(), out string? id))
        {
            return;
        }

        TweakViewModel? target = _vm.Items.FirstOrDefault(i => i.Tweak.Id == id);
        if (target is null)
        {
            return;
        }

        // Back to "All" so the card is in the list, then find it once the layout is done.
        _vm.ShowAll();
        Dispatcher.BeginInvoke(() => Highlight(target), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void Highlight(TweakViewModel target)
    {
        GroupsList.UpdateLayout();
        TweakGroup? group = _vm.Groups.FirstOrDefault(g => g.Items.Contains(target));
        if (group is null || GroupsList.ItemContainerGenerator.ContainerFromItem(group) is not DependencyObject groupContainer)
        {
            return;
        }

        if (FindChild<ItemsControl>(groupContainer) is not ItemsControl cards
            || cards.ItemContainerGenerator.ContainerFromItem(target) is not DependencyObject cardContainer
            || FindChild<Wpf.Ui.Controls.CardExpander>(cardContainer) is not Wpf.Ui.Controls.CardExpander card)
        {
            return;
        }

        card.IsExpanded = true;
        card.BringIntoView();
        card.SetResourceReference(Control.BorderBrushProperty, "AccentFillColorDefaultBrush");
        card.BorderThickness = new Thickness(2);

        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            card.ClearValue(Control.BorderBrushProperty);
            card.ClearValue(Control.BorderThicknessProperty);
        };
        timer.Start();
    }

    private static T? FindChild<T>(DependencyObject parent)
        where T : DependencyObject
    {
        int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T found)
            {
                return found;
            }

            if (FindChild<T>(child) is T deeper)
            {
                return deeper;
            }
        }

        return null;
    }
}
