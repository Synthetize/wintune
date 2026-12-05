using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WinTune.ViewModels;
using WinTune.Views.Controls;

namespace WinTune.Views.Pages;

/// <summary>
/// Keyboard page; the logic is in <see cref="KeyboardPageViewModel"/>. Here only what belongs to the view:
/// the editor dialog of a key, the key pressed after "Detect a key", and the list of running apps when it opens.
/// </summary>
public partial class KeyboardPage : Page
{
    private readonly KeyboardPageViewModel _vm = new();
    private bool _editing;

    public KeyboardPage()
    {
        InitializeComponent();
        DataContext = _vm;
        _vm.Remap.EditRequested += OnEditKey;
    }

    /// <summary>A key was chosen: its new action is picked in a dialog.</summary>
    private async void OnEditKey()
    {
        if (_editing)
        {
            return;
        }

        _editing = true;
        try
        {
            KeyRemapViewModel remap = _vm.Remap;
            var picker = new ActionPickerView { DataContext = remap };
            Wpf.Ui.Controls.ContentDialogResult result = await Dialogs.ShowEditorAsync(
                remap.EditorTitle, picker, "Set key", "Back to normal", remap, nameof(KeyRemapViewModel.HasPending));

            if (result == Wpf.Ui.Controls.ContentDialogResult.Primary)
            {
                remap.SetKeyCommand.Execute(null);
            }
            else if (result == Wpf.Ui.Controls.ContentDialogResult.Secondary)
            {
                remap.ClearKeyCommand.Execute(null);
            }

            remap.EndEdit();
        }
        finally
        {
            _editing = false;
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => _vm.Load();

    private void OnUnloaded(object sender, RoutedEventArgs e) => _vm.Remap.CancelDetect();

    private void OnPagePreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_vm.Remap.IsDetecting)
        {
            return;
        }

        e.Handled = true;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        _vm.Remap.OnDetected(KeyInterop.VirtualKeyFromKey(key));
    }

    private void OnRunningAppsOpened(object sender, System.EventArgs e) => _vm.Remap.RefreshRunningApps();
}
