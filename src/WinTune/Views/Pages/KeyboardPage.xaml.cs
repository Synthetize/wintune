using System.Windows;
using System.Windows.Controls;
using WinTune.ViewModels;

namespace WinTune.Views.Pages;

/// <summary>Keyboard page; the logic is in <see cref="KeyboardPageViewModel"/>.</summary>
public partial class KeyboardPage : Page
{
    private readonly KeyboardPageViewModel _vm = new();

    public KeyboardPage()
    {
        InitializeComponent();
        DataContext = _vm;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => _vm.Load();
}
