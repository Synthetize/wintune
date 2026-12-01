using System.Windows;
using System.Windows.Controls;
using WinTune.ViewModels;

namespace WinTune.Views.Pages;

/// <summary>Drivers page; the logic is in <see cref="DriverPageViewModel"/>.</summary>
public partial class DriverPage : Page
{
    private readonly DriverPageViewModel _vm = new();

    public DriverPage()
    {
        InitializeComponent();
        DataContext = _vm;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => _vm.Load();
}
