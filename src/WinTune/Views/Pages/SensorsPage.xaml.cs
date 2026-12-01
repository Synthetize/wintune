using System.Windows;
using System.Windows.Controls;
using WinTune.ViewModels;

namespace WinTune.Views.Pages;

/// <summary>Sensors page; the logic is in <see cref="SensorsPageViewModel"/>.</summary>
public partial class SensorsPage : Page
{
    private readonly SensorsPageViewModel _vm = new();

    public SensorsPage()
    {
        InitializeComponent();
        DataContext = _vm;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e) => await _vm.ActivateAsync();

    private void OnUnloaded(object sender, RoutedEventArgs e) => _vm.Deactivate();
}
