using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using WinTune.Core;

namespace WinTune;

public partial class App : Application
{
    private const string SingleInstanceName = @"Local\WinTune.SingleInstance";
    private const string ShowEventName = @"Local\WinTune.Show";
    private const string ShowAppsEventName = @"Local\WinTune.ShowApps";

    private Mutex? _singleInstance;

    /// <summary>True when the program is really exiting (icon menu or Windows sign-out).</summary>
    public static bool IsExiting { get; set; }

    // No window: "WinTune.exe --check-updates" (started by the scheduled task) looks for
    // app updates, shows a notification if there are new ones, and exits.
    protected override async void OnStartup(StartupEventArgs e)
    {
        if (HasArgument(e, BackgroundUpdates.CheckArgument))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            await BackgroundUpdates.RunBackgroundCheckAsync();

            Shutdown();
            return;
        }

        bool openApps = e.Args.Any(a => a.StartsWith(BackgroundUpdates.ProtocolScheme + ":", StringComparison.OrdinalIgnoreCase));

        // One copy at a time: if WinTune is already open (even in the notification area), bring it to the front.
        _singleInstance = new Mutex(true, SingleInstanceName, out bool isFirst);
        if (!isFirst)
        {
            try
            {
                using var existing = EventWaitHandle.OpenExisting(openApps ? ShowAppsEventName : ShowEventName);
                existing.Set();
            }
            catch (Exception)
            {
                // The first copy is not responding: nothing else to do.
            }

            Shutdown();
            return;
        }

        base.OnStartup(e);

        // The app does not exit by itself when the window closes: with the notification-area icon
        // WinTune keeps running with the window hidden (see HideMainWindow). When needed, OnMainWindowClosed exits.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        SessionEnding += (_, _) => IsExiting = true;
        StartShowListener(ShowEventName, openApps: false);
        StartShowListener(ShowAppsEventName, openApps: true);

        bool hideOnClose = AppSettings.Current.HideOnClose;
        if (hideOnClose)
        {
            TrayService.Enable();
        }

        // Removes the exe left by the previous self-update.
        SelfUpdateService.CleanupOldFile();

        // Accented-letters shortcuts (only if turned on) and remapped keys of the keyboard profile in use.
        KeyboardService.Apply();
        KeyboardProfileService.Refresh();

        // Mouse buttons changed in software mode.
        MouseButtonService.ApplyFromSettings();

        // Start with Windows: with the notification-area icon the window is not created at all.
        bool minimized = HasArgument(e, BackgroundUpdates.MinimizedArgument);
        if (!(hideOnClose && minimized))
        {
            ShowMainWindow(openApps, startMinimized: minimized);
        }
    }

    private static MainWindow? _window;

    /// <summary>
    /// The window was hidden in the notification area and is shown again. The pages still show what they had;
    /// the visible one checks again in the background, the others when they are opened.
    /// </summary>
    public static event Action? WindowReshown;

    /// <summary>
    /// Shows the window: creates it if it does not exist, shows it again if it was hidden in the notification area,
    /// or brings it to the front.
    /// </summary>
    public static void ShowMainWindow(bool openApps = false, bool startMinimized = false)
    {
        Application app = Current;

        app.Dispatcher.Invoke(() =>
        {
            MemoryTrimmer.Cancel();

            if (_window is null)
            {
                var window = new MainWindow(openApps, startMinimized);
                window.Closed += (_, _) => OnMainWindowClosed(window);
                _window = window;
                app.MainWindow = window;
                window.Show();
                return;
            }

            if (!_window.IsVisible)
            {
                _window.Show();

                // Raised once the window is on screen, so the pages know whether they are the visible one.
                app.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => WindowReshown?.Invoke()));
            }

            if (_window.WindowState == WindowState.Minimized)
            {
                _window.WindowState = WindowState.Normal;
            }

            if (openApps)
            {
                MainWindow target = _window;
                target.Dispatcher.BeginInvoke(
                    DispatcherPriority.ApplicationIdle,
                    new Action(() => target.NavigateTo(typeof(Views.Pages.AppPage))));
            }

            _window.Activate();
        });
    }

    /// <summary>
    /// The X with "Minimize on close": the window is hidden, not destroyed, so reopening it shows at once what it had.
    /// The memory it is not using is given back to Windows and the sensors are closed.
    /// </summary>
    public static void HideMainWindow(MainWindow window)
    {
        window.Hide();

        TrayService.Enable();
        TrayService.ShowHideHint();

        _ = Task.Run(SensorService.Reset);
        MemoryTrimmer.TrimSoon();
    }

    // The window has really closed (exit, or "Minimize on close" off): either exit, or stay in the notification area.
    private static void OnMainWindowClosed(MainWindow window)
    {
        if (ReferenceEquals(_window, window))
        {
            _window = null;
        }

        if (IsExiting || !AppSettings.Current.HideOnClose)
        {
            TrayService.Disable();
            Current.Shutdown();
            return;
        }

        TrayService.Enable();
        TrayService.ShowHideHint();

        // The sensors are closed (and the driver with them): they are not needed without a window.
        _ = Task.Run(SensorService.Reset);
        MemoryTrimmer.TrimSoon();
    }

    private static bool HasArgument(StartupEventArgs e, string argument) =>
        e.Args.Any(a => string.Equals(a, argument, StringComparison.OrdinalIgnoreCase));

    // A second start of WinTune wakes this copy through a named system event.
    private static void StartShowListener(string eventName, bool openApps)
    {
        var handle = new EventWaitHandle(false, EventResetMode.AutoReset, eventName);

        var thread = new Thread(() =>
        {
            while (handle.WaitOne())
            {
                TrayService.ShowWindow(openApps);
            }
        })
        {
            IsBackground = true,
            Name = "WinTune show listener",
        };

        thread.Start();
    }

    // An unexpected error must not close the program: it shows it and writes it to errors.log.
    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(ProfileService.DataFolder);
            File.AppendAllText(
                Path.Combine(ProfileService.DataFolder, "errors.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\n{e.Exception}\n\n");
        }
        catch
        {
            // If the log cannot be written the message is still shown.
        }

        e.Handled = true;

        // One message at a time: an error that repeats (for example while drawing a page) would otherwise open
        // a new message inside the previous one, over and over, until the program runs out of stack.
        if (_showingError)
        {
            return;
        }

        _showingError = true;
        try
        {
            MessageBox.Show(
                "An error occurred:\n\n" + e.Exception.Message,
                "WinTune",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            _showingError = false;
        }
    }

    private static bool _showingError;
}
