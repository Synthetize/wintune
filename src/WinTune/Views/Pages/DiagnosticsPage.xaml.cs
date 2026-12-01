using System.Windows;
using System.Windows.Controls;
using WinTune.ViewModels;

namespace WinTune.Views.Pages;

/// <summary>Diagnostics page; the logic is in <see cref="DiagnosticsPageViewModel"/>.</summary>
public partial class DiagnosticsPage : Page
{
    private readonly DiagnosticsPageViewModel _vm = new();

    public DiagnosticsPage()
    {
        InitializeComponent();
        DataContext = _vm;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e) => await _vm.ActivateAsync();
}
