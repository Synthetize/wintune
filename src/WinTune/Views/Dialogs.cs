using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Controls;

namespace WinTune.Views;

/// <summary>
/// Confirmation and information dialogs, shown inside the main window (ContentDialog).
/// If the window is not ready (for example at startup), a separate window is used.
/// </summary>
public static class Dialogs
{
    public static async Task<bool> ConfirmAsync(string title, string message, string confirmText = "Confirm")
    {
        return await ShowAsync(title, Text(message), confirmText, "Cancel") == ContentDialogResult.Primary;
    }

    public static async Task InfoAsync(string title, string message)
    {
        await ShowAsync(title, Text(message), null, "OK");
    }

    /// <summary>Confirmation with a ticked-or-not option under the message (for example "Create a restore point first").</summary>
    public static async Task<(bool Confirmed, bool Option)> ConfirmWithOptionAsync(
        string title, string message, string confirmText, string optionText, bool optionChecked)
    {
        var option = new System.Windows.Controls.CheckBox { Content = optionText, IsChecked = optionChecked, Margin = new Thickness(0, 14, 0, 0) };
        var panel = new StackPanel();
        panel.Children.Add(Text(message));
        panel.Children.Add(option);

        bool confirmed = await ShowAsync(title, panel, confirmText, "Cancel") == ContentDialogResult.Primary;
        return (confirmed, option.IsChecked == true);
    }

    /// <summary>Asks for a text. Returns null if the user cancels.</summary>
    public static async Task<string?> PromptAsync(string title, string message, string initialText, string confirmText = "Save")
    {
        var input = new Wpf.Ui.Controls.TextBox
        {
            Text = initialText,
            MinWidth = 380,
            Margin = new Thickness(0, 10, 0, 0),
        };

        var panel = new StackPanel();
        panel.Children.Add(Text(message));
        panel.Children.Add(input);

        return await ShowAsync(title, panel, confirmText, "Cancel") == ContentDialogResult.Primary ? input.Text.Trim() : null;
    }

    private static System.Windows.Controls.TextBlock Text(string message) =>
        new() { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 520 };

    private static async Task<ContentDialogResult> ShowAsync(string title, object content, string? primary, string close)
    {
        if (Application.Current?.MainWindow is MainWindow { IsLoaded: true } main && main.DialogHostControl is ContentDialogHost host)
        {
            var dialog = new ContentDialog(host)
            {
                Title = title,
                Content = content,
                CloseButtonText = close,
            };

            if (primary is not null)
            {
                dialog.PrimaryButtonText = primary;
                dialog.DefaultButton = ContentDialogButton.Primary;
            }

            return await dialog.ShowAsync();
        }

        // Fallback: separate window (no main window yet).
        var box = new Wpf.Ui.Controls.MessageBox
        {
            Title = title,
            Content = content,
            CloseButtonText = close,
        };

        if (primary is not null)
        {
            box.PrimaryButtonText = primary;
        }

        Wpf.Ui.Controls.MessageBoxResult result = await box.ShowDialogAsync();
        return result == Wpf.Ui.Controls.MessageBoxResult.Primary ? ContentDialogResult.Primary : ContentDialogResult.None;
    }

    /// <summary>
    /// Confirmation centered on the window, with a countdown: true only if the user presses the main button.
    /// When the time runs out it closes by itself (as Windows does after changing the display settings).
    /// </summary>
    public static async Task<bool> ConfirmCountdownAsync(
        string title,
        System.Func<int, string> message,
        string confirmText,
        string cancelText,
        int seconds)
    {
        var text = new System.Windows.Controls.TextBlock
        {
            MaxWidth = 380,
            TextWrapping = TextWrapping.Wrap,
            Text = message(seconds),
        };

        var box = new Wpf.Ui.Controls.MessageBox
        {
            Title = title,
            Content = text,
            PrimaryButtonText = confirmText,
            CloseButtonText = cancelText,
        };

        if (Application.Current?.MainWindow is Window owner)
        {
            box.Owner = owner;
            box.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }

        var timer = new System.Windows.Threading.DispatcherTimer { Interval = System.TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            seconds--;
            if (seconds <= 0)
            {
                timer.Stop();
                box.Close();
            }
            else
            {
                text.Text = message(seconds);
            }
        };

        timer.Start();

        try
        {
            Wpf.Ui.Controls.MessageBoxResult result = await box.ShowDialogAsync();
            return result == Wpf.Ui.Controls.MessageBoxResult.Primary;
        }
        finally
        {
            timer.Stop();
        }
    }
}
