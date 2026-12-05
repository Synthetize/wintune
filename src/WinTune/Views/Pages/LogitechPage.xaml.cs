using System.Windows;
using System.Windows.Controls;
using WinTune.ViewModels;
using WinTune.Views.Controls;

namespace WinTune.Views.Pages;

/// <summary>
/// Mouse page. The logic is in <see cref="LogitechPageViewModel"/>; here only what belongs to the view:
/// the editor dialog of a button and the list of running apps when it opens.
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

        // A button of the drawing was clicked: its new action is picked in a dialog.
        LogitechRowViewModel.ButtonEditRequested += OnEditButton;
    }

    private bool _editing;

    private async void OnEditButton(LogitechRowViewModel row)
    {
        if (_editing || !IsVisible)
        {
            return;
        }

        _editing = true;
        try
        {
            var picker = new ActionPickerView { DataContext = row };
            Wpf.Ui.Controls.ContentDialogResult result = await Dialogs.ShowEditorAsync(
                row.EditorTitle, picker, "Set button", "Back to default", row, nameof(LogitechRowViewModel.HasPending));

            if (result == Wpf.Ui.Controls.ContentDialogResult.Primary)
            {
                await row.SetButtonCommand.ExecuteAsync(null);
            }
            else if (result == Wpf.Ui.Controls.ContentDialogResult.Secondary)
            {
                await row.DefaultButtonCommand.ExecuteAsync(null);
            }

            row.EndEdit();
        }
        finally
        {
            _editing = false;
        }
    }

    private async void OnLoaded(object sender, RoutedEventArgs e) => await _vm.EnsureScannedAsync();

    private void OnRunningAppsOpened(object sender, System.EventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is LogitechRowViewModel row)
        {
            row.RefreshRunningApps();
        }
    }
}
