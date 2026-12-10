using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using WinTune.Core;

namespace WinTune.Views.Pages;

/// <summary>
/// Hosts the OpenMouse web app in WebView2 (the Edge engine). Everything here is view hosting, so it stays in the code-behind.
/// </summary>
public partial class OpenMousePage : Page
{
    private const string Address = "https://control.openmouse.app/";

    // The OpenMouse app needs at least 900 x 600 (CSS pixels = WPF units at 100% zoom).
    private const double WebMinWidth = 900;
    private const double WebMinHeight = 600;

    private bool _started;
    private Window? _window;
    private double _oldMinWidth;
    private double _oldMinHeight;
    private ScrollViewer? _scroller;
    private Window? _host;

    public OpenMousePage()
    {
        InitializeComponent();
        Unloaded += OnUnloaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        // After the layout, so the sizes of the window and of the page are known.
        _ = Dispatcher.BeginInvoke(() =>
        {
            _scroller = FindScroller();
            _host = Window.GetWindow(this);
            if (_host is not null)
            {
                _host.SizeChanged += OnHostSizeChanged;
                _host.StateChanged += OnHostSizeChanged;
            }

            FitToViewport();
            LockWindowMinimum();
        }, System.Windows.Threading.DispatcherPriority.Loaded);

        // Once more when everything is drawn: right after the tab opens some sizes are not final yet.
        _ = Dispatcher.BeginInvoke(() => FitToViewport(), System.Windows.Threading.DispatcherPriority.ContextIdle);

        if (_started)
        {
            return;
        }

        _started = true;
        await StartAsync();
    }

    private async Task StartAsync()
    {
        try
        {
            // Own data folder: next to the exe it may not be writable, and it keeps the site's data with WinTune's.
            string folder = Path.Combine(ProfileService.DataFolder, "WebView2");
            CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync(null, folder);
            await Web.EnsureCoreWebView2Async(environment);

            CoreWebView2 core = Web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = true;
            core.PermissionRequested += OnPermissionRequested;
            core.NewWindowRequested += OnNewWindowRequested;
            core.NavigationCompleted += OnNavigationCompleted;
            core.Navigate(Address);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            ShowError("The Microsoft Edge WebView2 Runtime is not installed. It is part of Windows 11; on Windows 10 it can be downloaded from Microsoft. Meanwhile use Open in browser.");
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    // The page belongs to OpenMouse: the permissions it asks for (if any) are allowed without a prompt.
    private void OnPermissionRequested(object? sender, CoreWebView2PermissionRequestedEventArgs e)
    {
        if (Uri.TryCreate(e.Uri, UriKind.Absolute, out Uri? uri) && uri.Host.EndsWith("openmouse.app", StringComparison.OrdinalIgnoreCase))
        {
            e.State = CoreWebView2PermissionState.Allow;
        }
    }

    // Links that open a new window (documentation, GitHub) go to the normal browser.
    private void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        UrlUtil.Open(e.Uri);
    }

    private async void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess)
        {
            StatusText.Text = "The page did not load (" + e.WebErrorStatus + "). Check the internet connection, then press Reload.";
            return;
        }

        string hid = await Web.CoreWebView2.ExecuteScriptAsync("'hid' in navigator");
        StatusText.Text = hid == "true"
            ? "Loaded. WebHID is available: connect the mouse from the page. If the device list does not open, use Open in browser."
            : "Loaded, but WebHID is not available here: use Open in browser.";
    }

    /// <summary>
    /// While this tab is open the window cannot be made smaller than what the web page needs,
    /// with the page scrolled to the top (the web view is a native window and is drawn above the rest).
    /// </summary>
    private void LockWindowMinimum()
    {
        Window? window = Window.GetWindow(this);
        if (window is null || !IsLoaded || ActualWidth <= 0)
        {
            return;
        }

        if (_window is null)
        {
            _window = window;
            _oldMinWidth = window.MinWidth;
            _oldMinHeight = window.MinHeight;
        }

        // Width: side menu and borders of the window, plus the margins of this page, plus the web view.
        double chrome = window.ActualWidth - ActualWidth;
        double width = chrome + Root.Margin.Left + Root.Margin.Right + WebMinWidth + 2;

        // Height: from the top of the window to the web view, plus the web view, plus a small margin.
        double top = WebHost.TranslatePoint(new Point(0, 0), window).Y;
        double height = Math.Max(top, 0) + WebMinHeight + 2 + Root.Margin.Bottom + 8;

        // Never larger than the screen (small or scaled screens): there the page can still be scrolled.
        Rect screen = SystemParameters.WorkArea;
        window.MinWidth = Math.Max(_oldMinWidth, Math.Min(Math.Ceiling(width), screen.Width));
        window.MinHeight = Math.Max(_oldMinHeight, Math.Min(Math.Ceiling(height), screen.Height));
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_host is not null)
        {
            _host.SizeChanged -= OnHostSizeChanged;
            _host.StateChanged -= OnHostSizeChanged;
            _host = null;
        }

        _scroller = null;

        RestoreWindowMinimum();
    }

    // After the window has its new size and the layout is done.
    private void OnHostSizeChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(() => FitToViewport(), System.Windows.Threading.DispatcherPriority.Loaded);

    /// <summary>The scroll viewer of the window that holds the pages (the section header scrolls with it).</summary>
    private ScrollViewer? FindScroller()
    {
        DependencyObject? node = this;
        while (node is not null)
        {
            node = System.Windows.Media.VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node);
            if (node is ScrollViewer scroller)
            {
                return scroller;
            }
        }

        return null;
    }

    /// <summary>
    /// The page reaches the bottom of the window, so the web view fills all the height below the section header without scrolling.
    /// Never smaller than what the web view needs (900 x 600).
    /// </summary>
    private void FitToViewport()
    {
        if (!IsLoaded || _host?.Content is not FrameworkElement content || content.ActualHeight <= 0)
        {
            return;
        }

        // Top of this page in the window, as if the page were scrolled to the top.
        double top = TranslatePoint(new Point(0, 0), content).Y + (_scroller?.VerticalOffset ?? 0);
        double chrome = WebHost.TranslatePoint(new Point(0, 0), this).Y + Root.Margin.Bottom;
        double minimum = chrome + WebHost.MinHeight;
        double height = Math.Max(minimum, Math.Floor(content.ActualHeight - top));
        if (Math.Abs(Height - height) > 0.5 || double.IsNaN(Height))
        {
            Height = height;
        }
    }

    private void RestoreWindowMinimum()
    {
        if (_window is not null)
        {
            _window.MinWidth = _oldMinWidth;
            _window.MinHeight = _oldMinHeight;
            _window = null;
        }
    }

    private void OnReloadClick(object sender, RoutedEventArgs e)
    {
        if (Web.CoreWebView2 is null)
        {
            _ = StartAsync();
        }
        else
        {
            StatusText.Text = "Loading...";
            Web.CoreWebView2.Navigate(Address);
        }
    }

    private void OnBrowserClick(object sender, RoutedEventArgs e) => UrlUtil.Open(Address);

    private void ShowError(string message)
    {
        ErrorBar.Message = message;
        ErrorBar.IsOpen = true;
        WebHost.Visibility = Visibility.Collapsed;
        StatusText.Text = "";
    }
}
