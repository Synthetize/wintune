using System.Windows;
using System.Windows.Controls;
using WinTune.ViewModels;

namespace WinTune.Views.Pages;

/// <summary>Macros shared by the mouse and the keyboard; the editor is <see cref="Controls.MacroEditorView"/>.</summary>
public partial class MacrosPage : Page
{
    public MacrosPage()
    {
        InitializeComponent();
        DataContext = MacroEditorViewModel.Shared;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // First opening: the first macro is shown. Afterwards the macro being edited stays selected.
        if (MacroEditorViewModel.Shared.Current is null)
        {
            MacroEditorViewModel.Shared.Reload();
        }
    }

    /// <summary>Opens this page from the editors of the mouse buttons and of the keys.</summary>
    public static void Open()
    {
        if (Application.Current.MainWindow is MainWindow main)
        {
            main.NavigateTo(typeof(MacrosPage));
        }
    }
}
