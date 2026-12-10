using System.Linq;
using WinTune.Core;
using WinTune.Views.Pages;

namespace WinTune;

public partial class MainWindow : Wpf.Ui.Controls.FluentWindow
{
    /// <param name="openApps">Opens the Apps page instead of the Overview (click on the updates notification).</param>
    /// <param name="startMinimized">Starts minimized in the taskbar (start with Windows without the notification-area icon).</param>
    public MainWindow(bool openApps = false, bool startMinimized = false)
    {
        InitializeComponent();

        // Theme: the one of Windows (light, dark, high contrast) unless a fixed one is chosen in Settings.
        ThemeService.Apply(this);

        // Global search: results while typing, Enter opens the first one, Ctrl+F jumps to the box.
        SearchBox.TextChanged += (_, args) =>
        {
            if (args.Reason == Wpf.Ui.Controls.AutoSuggestionBoxTextChangeReason.UserInput)
            {
                // Handled: our own matching (titles, keywords, places) replaces the built-in filter.
                args.Handled = true;
                System.Collections.Generic.List<Views.SearchItem> results = Views.SearchIndex.Find(args.Text);
                ShowResults(results);

                // Applied again after the box has finished its own handling of the typed text.
                Dispatcher.BeginInvoke(() => ShowResults(results), System.Windows.Threading.DispatcherPriority.Input);
            }
        };
        SearchBox.SuggestionChosen += (_, args) =>
        {
            if (args.SelectedItem is Views.SearchItem item)
            {
                OpenSearchResult(item);
            }
        };
        SearchBox.QuerySubmitted += (_, args) =>
        {
            if (Views.SearchIndex.Find(args.QueryText).FirstOrDefault() is Views.SearchItem first)
            {
                OpenSearchResult(first);
            }
        };
        // The search box sits in the middle of the window, whatever the width of the title and the buttons.
        SearchBox.RenderTransform = _searchShift;
        SizeChanged += (_, _) => Dispatcher.BeginInvoke(CenterSearchBox, System.Windows.Threading.DispatcherPriority.Loaded);
        Loaded += (_, _) => Dispatcher.BeginInvoke(CenterSearchBox, System.Windows.Threading.DispatcherPriority.Loaded);

        PreviewKeyDown += (_, args) =>
        {
            if (args.Key == System.Windows.Input.Key.F && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
            {
                SearchBox.Focus();
                args.Handled = true;
            }
        };

        if (startMinimized)
        {
            WindowState = System.Windows.WindowState.Minimized;
        }

        // A minimized window is not needed: the unused memory is given back to Windows.
        StateChanged += (_, _) =>
        {
            if (WindowState == System.Windows.WindowState.Minimized)
            {
                MemoryTrimmer.TrimSoon();
            }
            else
            {
                MemoryTrimmer.Cancel();
            }
        };

        Loaded += (_, _) =>
        {
            if (openApps)
            {
                NavigateTo(typeof(AppPage));
            }
            else
            {
                RootNavigation.Navigate(typeof(OverviewPage));
            }
        };
    }

    /// <summary>The X with "Minimize on close" on hides the window instead of closing it (the pages keep their state).</summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!App.IsExiting && AppSettings.Current.HideOnClose)
        {
            e.Cancel = true;
            App.HideMainWindow(this);
            return;
        }

        base.OnClosing(e);
    }

    private void ShowResults(System.Collections.Generic.List<Views.SearchItem> results)
    {
        SearchBox.ItemsSource = results;
        SearchBox.IsSuggestionListOpen = results.Count > 0 && SearchBox.Text.Trim().Length > 0;
    }

    private readonly System.Windows.Media.TranslateTransform _searchShift = new();

    private void CenterSearchBox()
    {
        if (!SearchBox.IsLoaded || ActualWidth <= 0)
        {
            return;
        }

        SearchBox.Width = System.Math.Clamp(ActualWidth * 0.36, 260, 460);
        SearchBox.UpdateLayout();
        System.Windows.Point position = SearchBox.TransformToAncestor(this).Transform(new System.Windows.Point(0, 0));
        double target = (ActualWidth - SearchBox.ActualWidth) / 2;
        _searchShift.X += target - position.X;
    }

    private void OpenSearchResult(Views.SearchItem item)
    {
        SearchBox.IsSuggestionListOpen = false;
        SearchBox.Text = "";
        if (item.TweakId is string id)
        {
            OptimizationsPage.RequestHighlight(item.Page, id);
        }

        NavigateTo(item.Page, item.Part);
    }

    /// <summary>Where the short notices (with Undo) appear, at the bottom of the window.</summary>
    public Wpf.Ui.Controls.SnackbarPresenter SnackbarHostControl => SnackbarHost;

    /// <summary>Host of the dialogs shown inside the window.</summary>
    public Wpf.Ui.Controls.ContentDialogHost DialogHostControl => DialogHost;

    // Pages that are a tab of a section, and the section that shows them.
    private static readonly System.Collections.Generic.Dictionary<System.Type, System.Type> Sections = new()
    {
        [typeof(AppPage)] = typeof(AppsSectionPage),
        [typeof(ToolPage)] = typeof(AppsSectionPage),
        [typeof(UpdatesPage)] = typeof(UpdatesDriversPage),
        [typeof(DriverPage)] = typeof(UpdatesDriversPage),
        [typeof(LogitechPage)] = typeof(DevicesPage),
        [typeof(KeyboardPage)] = typeof(DevicesPage),
        [typeof(MacrosPage)] = typeof(DevicesPage),
        [typeof(OpenMousePage)] = typeof(DevicesPage),
        [typeof(SensorsPage)] = typeof(MonitoringPage),
        [typeof(DiagnosticsPage)] = typeof(MonitoringPage),
    };

    /// <summary>Switches to another page, as if the user picked it from the side menu (a tab opens its section).</summary>
    public void NavigateTo(System.Type pageType, string? part = null)
    {
        if (Sections.TryGetValue(pageType, out System.Type? section))
        {
            TabbedPage.Request(section, pageType, part);
            RootNavigation.Navigate(section);
            return;
        }

        // The cleanup and the scheduled shutdown are at the bottom of Home.
        RootNavigation.Navigate(pageType == typeof(UtilitiesPage) ? typeof(OverviewPage) : pageType);
    }
}
