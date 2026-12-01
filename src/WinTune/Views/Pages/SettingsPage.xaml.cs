using System.Windows;
using System.Windows.Controls;
using WinTune.ViewModels;

namespace WinTune.Views.Pages;

/// <summary>Settings of WinTune itself; the logic is in <see cref="SettingsPageViewModel"/>.</summary>
public partial class SettingsPage : Page
{
    private readonly SettingsPageViewModel _vm = new();

    public SettingsPage()
    {
        InitializeComponent();
        DataContext = _vm;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e) => await _vm.LoadAsync();
}
