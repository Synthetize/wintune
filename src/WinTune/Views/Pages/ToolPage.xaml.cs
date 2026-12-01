using System.Windows;
using System.Windows.Controls;
using WinTune.ViewModels;

namespace WinTune.Views.Pages;

/// <summary>Tools tab of Apps; the logic is in <see cref="ToolPageViewModel"/>.</summary>
public partial class ToolPage : Page
{
    private readonly ToolPageViewModel _vm = new();

    public ToolPage()
    {
        InitializeComponent();
        DataContext = _vm;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e) => await _vm.ActivateAsync();
}
