using System.Windows;
using System.Windows.Controls;
using WinTune.ViewModels;

namespace WinTune.Views.Pages;

/// <summary>Windows Update page; the logic is in <see cref="UpdatesPageViewModel"/>.</summary>
public partial class UpdatesPage : Page
{
    private readonly UpdatesPageViewModel _vm = new();

    public UpdatesPage()
    {
        InitializeComponent();
        DataContext = _vm;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => _vm.Load();
}
