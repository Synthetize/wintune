using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Navigation;

namespace WinTune.Views.Pages;

/// <summary>A page whose parts can be shown one at a time by the tabs of its section.</summary>
public interface ISectionedPage
{
    System.Threading.Tasks.Task ShowSectionAsync(string section);
}

/// <summary>A tab: label, page, and optionally the part of the page it shows.</summary>
public sealed record SectionTab(string Label, Type Page, string? Part = null);

/// <summary>
/// A section of the side menu with a row of tabs at the top: each tab shows one page (or one part of it).
/// The pages are created the first time they are shown and then kept.
/// </summary>
public abstract class TabbedPage : Page
{
    private static readonly Dictionary<Type, TabbedPage> Instances = new();
    private static readonly Dictionary<Type, (Type Page, string? Part)> Pending = new();

    private readonly SectionTab[] _tabs;
    private readonly Dictionary<Type, Page> _pages = new();
    private readonly WrapPanel _bar = new() { Margin = new Thickness(0, 16, 0, 0) };
    private readonly Frame _frame = new() { NavigationUIVisibility = NavigationUIVisibility.Hidden, Focusable = false };

    protected TabbedPage(string title, string description, params (string Label, Type Page)[] tabs)
        : this(title, description, tabs.Select(t => new SectionTab(t.Label, t.Page)).ToArray())
    {
    }

    protected TabbedPage(string title, string description, SectionTab[] tabs)
    {
        Title = title;
        _tabs = tabs;
        SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");

        var header = new StackPanel { Margin = new Thickness(32, 24, 32, 0), MaxWidth = 1040 };
        header.Children.Add(new Wpf.Ui.Controls.TextBlock { Text = title, FontTypography = Wpf.Ui.Controls.FontTypography.Title });

        var caption = new Wpf.Ui.Controls.TextBlock
        {
            Text = description,
            FontTypography = Wpf.Ui.Controls.FontTypography.Body,
            Margin = new Thickness(0, 4, 0, 0),
            TextWrapping = TextWrapping.Wrap,
        };
        caption.SetResourceReference(ForegroundProperty, "TextFillColorSecondaryBrush");
        header.Children.Add(caption);

        foreach (SectionTab tab in tabs)
        {
            var button = new ToggleButton { Content = tab.Label, Tag = tab, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(14, 6, 14, 6) };
            button.Click += (_, _) => Show(tab);
            _bar.Children.Add(button);
        }

        header.Children.Add(_bar);

        // The frame keeps no history: the tabs are the navigation.
        _frame.Navigated += (_, _) =>
        {
            while (_frame.CanGoBack)
            {
                _frame.RemoveBackEntry();
            }
        };

        var root = new StackPanel();
        root.Children.Add(header);
        root.Children.Add(_frame);
        Content = root;

        Instances[GetType()] = this;
        Show(Pending.Remove(GetType(), out (Type Page, string? Part) first) ? Find(first.Page, first.Part) : tabs[0]);
    }

    public bool Hosts(Type page) => _tabs.Any(t => t.Page == page);

    private SectionTab Find(Type page, string? part) =>
        _tabs.FirstOrDefault(t => t.Page == page && (part is null || t.Part == part))
        ?? _tabs.FirstOrDefault(t => t.Page == page)
        ?? _tabs[0];

    public void Show(Type pageType, string? part = null) => Show(Find(pageType, part));

    private void Show(SectionTab tab)
    {
        if (!_pages.TryGetValue(tab.Page, out Page? page))
        {
            page = (Page)Activator.CreateInstance(tab.Page)!;
            Page created = page;
            created.Loaded += (_, _) => PageChrome.HideTitle(created);
            _pages[tab.Page] = page;
        }

        if (tab.Part is not null && page is ISectionedPage sectioned)
        {
            _ = sectioned.ShowSectionAsync(tab.Part);
        }

        if (!ReferenceEquals(_frame.Content, page))
        {
            _frame.Content = page;
        }

        foreach (ToggleButton button in _bar.Children.OfType<ToggleButton>())
        {
            button.IsChecked = ReferenceEquals(button.Tag, tab);
        }
    }

    /// <summary>Opens a tab of a section, now if the section exists, otherwise when it is created.</summary>
    public static void Request(Type section, Type page, string? part = null)
    {
        if (Instances.TryGetValue(section, out TabbedPage? existing))
        {
            existing.Show(page, part);
        }
        else
        {
            Pending[section] = (page, part);
        }
    }
}

public sealed class AppsSectionPage : TabbedPage
{
    public AppsSectionPage()
        : base("Apps", "Install, update and remove programs, and the tools WinTune can set up for you.", new[]
        {
            new SectionTab("Updates", typeof(AppPage), "Updates"),
            new SectionTab("Install", typeof(AppPage), "Install"),
            new SectionTab("Uninstall", typeof(AppPage), "Uninstall"),
            new SectionTab("Preinstalled", typeof(AppPage), "Preinstalled"),
            new SectionTab("Startup", typeof(AppPage), "Startup"),
            new SectionTab("Tools", typeof(ToolPage)),
        })
    {
    }
}

public sealed class UpdatesDriversPage : TabbedPage
{
    public UpdatesDriversPage()
        : base("Updates & drivers", "How Windows Update behaves, and the drivers of this PC.",
            ("Windows Update", typeof(UpdatesPage)), ("Drivers", typeof(DriverPage)))
    {
    }
}

public sealed class DevicesPage : TabbedPage
{
    public DevicesPage()
        : base("Devices & Macros", "Settings of the mouse and the keyboard, and the macros they share.",
            ("Mouse", typeof(LogitechPage)), ("Keyboard", typeof(KeyboardPage)), ("Macros", typeof(MacrosPage)))
    {
    }
}

public sealed class MonitoringPage : TabbedPage
{
    public MonitoringPage()
        : base("Monitoring", "Temperatures, clocks and fans, and the Windows events that explain crashes.",
            ("Sensors", typeof(SensorsPage)), ("Diagnostics", typeof(DiagnosticsPage)))
    {
    }
}
