using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Controls;

namespace WinTune.Views;

/// <summary>Short notice at the bottom of the window after a change, with an Undo button.</summary>
public static class Notices
{
    private static readonly TimeSpan Duration = TimeSpan.FromSeconds(6);

    private static Snackbar? _current;

    /// <summary>Shows "title / message" for 6 seconds. Undo runs <paramref name="undo"/> and closes the notice.</summary>
    public static void ShowUndo(string title, string message, Func<Task> undo)
    {
        Application.Current?.Dispatcher.Invoke(() =>
        {
            if (Application.Current.MainWindow is not MainWindow { IsLoaded: true } main)
            {
                return;
            }

            var text = new System.Windows.Controls.TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
            };

            var undoButton = new Wpf.Ui.Controls.Button
            {
                Content = "Undo",
                Icon = new SymbolIcon(SymbolRegular.ArrowUndo24),
                Margin = new Thickness(12, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };

            var content = new Grid();
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(undoButton, 1);
            content.Children.Add(text);
            content.Children.Add(undoButton);

            // Only the last notice is shown: a new change replaces the previous one.
            if (_current is not null)
            {
                _ = main.SnackbarHostControl.HideCurrent();
            }

            var bar = new Snackbar(main.SnackbarHostControl)
            {
                Title = title,
                Content = content,
                Timeout = Duration,
                Appearance = ControlAppearance.Secondary,
                Icon = new SymbolIcon(SymbolRegular.Checkmark24),
                IsCloseButtonEnabled = true,
            };

            undoButton.Click += async (_, _) =>
            {
                undoButton.IsEnabled = false;
                _ = main.SnackbarHostControl.HideCurrent();
                await undo();
            };

            _current = bar;
            bar.Show(true);
        });
    }
}
