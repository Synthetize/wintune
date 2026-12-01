using System.Windows;
using System.Windows.Controls;
using WinTune.ViewModels;

namespace WinTune.Views.Pages;

/// <summary>Timed shutdown and disk cleanup (shown at the bottom of Home); the logic is in <see cref="UtilitiesPageViewModel"/>.</summary>
public partial class UtilitiesPage : Page
{
    private readonly UtilitiesPageViewModel _vm = new();

    public UtilitiesPage()
    {
        InitializeComponent();
        DataContext = _vm;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e) => await _vm.ActivateAsync();

    private void OnUnloaded(object sender, RoutedEventArgs e) => _vm.Deactivate();
}
