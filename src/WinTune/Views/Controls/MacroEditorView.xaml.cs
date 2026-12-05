using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WinTune.Core;
using WinTune.ViewModels;

namespace WinTune.Views.Controls;

/// <summary>
/// Macro editor shared by the Mouse and Keyboard pages. Here only what belongs to the view:
/// while recording, the keys and mouse buttons pressed over the WinTune window become steps.
/// </summary>
public partial class MacroEditorView : UserControl
{
    private Window? _window;

    public MacroEditorView()
    {
        InitializeComponent();
    }

    private MacroEditorViewModel? Vm => DataContext as MacroEditorViewModel;

    // The whole window is watched (not only this card), so clicks anywhere over WinTune are recorded.
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _window = Window.GetWindow(this);
        if (_window is null)
        {
            return;
        }

        _window.PreviewKeyDown += OnPreviewKeyDown;
        _window.PreviewKeyUp += OnPreviewKeyUp;
        _window.PreviewMouseDown += OnPreviewMouseDown;
        _window.PreviewMouseUp += OnPreviewMouseUp;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_window is not null)
        {
            _window.PreviewKeyDown -= OnPreviewKeyDown;
            _window.PreviewKeyUp -= OnPreviewKeyUp;
            _window.PreviewMouseDown -= OnPreviewMouseDown;
            _window.PreviewMouseUp -= OnPreviewMouseUp;
            _window = null;
        }

        // Leaving the page stops a recording in progress.
        if (Vm is { Recording: true } vm)
        {
            vm.ToggleRecordCommand.Execute(null);
        }
    }

    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e) => RecordMouse(e, down: true);

    private void OnPreviewMouseUp(object sender, MouseButtonEventArgs e) => RecordMouse(e, down: false);

    private void RecordMouse(MouseButtonEventArgs e, bool down)
    {
        if (Vm is not { Recording: true } vm || !IsVisible)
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
        vm.AddRecorded(new MacroStep { Kind = down ? "MouseDown" : "MouseUp", Button = button });
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e) => RecordKey(e, down: true);

    private void OnPreviewKeyUp(object sender, KeyEventArgs e) => RecordKey(e, down: false);

    private void RecordKey(KeyEventArgs e, bool down)
    {
        if (Vm is not { Recording: true } vm || !IsVisible)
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
            vm.AddRecorded(new MacroStep { Kind = down ? "Down" : "Up", Key = hid });
        }
    }
}
