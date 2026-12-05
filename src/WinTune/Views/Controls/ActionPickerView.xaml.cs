using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WinTune.Views.Pages;

namespace WinTune.Views.Controls;

/// <summary>Picker of the new action of a mouse button or a keyboard key (content of the editor dialog).</summary>
public partial class ActionPickerView : UserControl
{
    public ActionPickerView()
    {
        InitializeComponent();
    }

    /// <summary>
    /// For a keyboard key the Keyboard tab comes first and opens selected; for a mouse button Functions stays first.
    /// </summary>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        bool keysFirst = DataContext is ViewModels.KeyRemapViewModel;
        if (keysFirst && Tabs.Items.IndexOf(KeyboardTab) > 0)
        {
            Tabs.Items.Remove(KeyboardTab);
            Tabs.Items.Insert(0, KeyboardTab);
        }

        Tabs.SelectedIndex = 0;
    }

    /// <summary>"Create or edit macros": the dialog closes without changes and the Macros tab opens.</summary>
    private void OnOpenMacrosClick(object sender, RoutedEventArgs e)
    {
        for (DependencyObject? d = this; d is not null; d = VisualTreeHelper.GetParent(d))
        {
            if (d is Wpf.Ui.Controls.ContentDialog dialog)
            {
                dialog.Hide(Wpf.Ui.Controls.ContentDialogResult.None);
                break;
            }
        }

        MacrosPage.Open();
    }
}
