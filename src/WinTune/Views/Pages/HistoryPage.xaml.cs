using System.Windows;
using System.Windows.Controls;
using WinTune.ViewModels;

namespace WinTune.Views.Pages;

/// <summary>Change history with undo, restore points and profiles; the logic is in <see cref="HistoryPageViewModel"/>.</summary>
public partial class HistoryPage : Page
{
    private readonly HistoryPageViewModel _vm = new();

    public HistoryPage()
    {
        InitializeComponent();
        DataContext = _vm;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e) => await _vm.LoadAsync();
}
