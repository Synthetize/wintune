using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WinTune.Core;
using WinTune.ViewModels;

namespace WinTune.Views.Pages;

/// <summary>
/// Mouse page. The logic is in <see cref="LogitechPageViewModel"/>; here only what belongs to the view:
/// recording keys and mouse buttons for a macro, and the list of running apps when it opens.
/// </summary>
public partial class LogitechPage : Page
{
    private readonly LogitechPageViewModel _vm = new();

    public LogitechPage()
    {
        InitializeComponent();
        DataContext = _vm;

        // Back from the notification area: the cards stay as they were and the devices are searched again in the background.
        App.WindowReshown += () => _ = _vm.OnWindowReshownAsync(IsVisible);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e) => await _vm.EnsureScannedAsync();

    private void OnRunningAppsOpened(object sender, System.EventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is LogitechRowViewModel row)
        {
            row.RefreshRunningApps();
        }
    }

    // ---- Recording a macro: keys and mouse buttons pressed over WinTune become steps ----

    private void OnPagePreviewMouseDown(object sender, MouseButtonEventArgs e) => RecordMouse(e, down: true);

    private void OnPagePreviewMouseUp(object sender, MouseButtonEventArgs e) => RecordMouse(e, down: false);

    private void RecordMouse(MouseButtonEventArgs e, bool down)
    {
        if (!_vm.Macro.Recording)
        {
            return;
        }

        // The click on "Stop recording" is not a step.
        for (DependencyObject? d = e.OriginalSource as DependencyObject; d is not null;
             d = d is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d == RecordButton)
            {
                return;
            }
        }

        int button = e.ChangedButton switch
        {
            MouseButton.Left => 0,
            MouseButton.Right => 1,
            MouseButton.Middle => 2,
            MouseButton.XButton1 => 3,
            _ => 4,
        };

        e.Handled = true;
        _vm.Macro.AddRecorded(new MacroStep { Kind = down ? "MouseDown" : "MouseUp", Button = button });
    }

    private void OnPagePreviewKeyDown(object sender, KeyEventArgs e) => RecordKey(e, down: true);

    private void OnPagePreviewKeyUp(object sender, KeyEventArgs e) => RecordKey(e, down: false);

    private void RecordKey(KeyEventArgs e, bool down)
    {
        if (!_vm.Macro.Recording)
        {
            return;
        }

        e.Handled = true;
        if (e.IsRepeat)
        {
            return;
        }

        Key key = e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        byte hid = MouseButtonService.VkToHid(KeyInterop.VirtualKeyFromKey(key));
        if (hid != 0)
        {
            _vm.Macro.AddRecorded(new MacroStep { Kind = down ? "Down" : "Up", Key = hid });
        }
    }
}
