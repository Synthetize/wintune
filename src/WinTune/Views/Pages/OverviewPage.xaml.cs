using System.Windows;
using System.Windows.Controls;
using WinTune.ViewModels;

namespace WinTune.Views.Pages;

/// <summary>Home; the logic is in <see cref="OverviewPageViewModel"/>.</summary>
public partial class OverviewPage : Page
{
    private readonly OverviewPageViewModel _vm = new();

    public OverviewPage()
    {
        InitializeComponent();
        DataContext = _vm;

        // Disk cleanup and scheduled shutdown, shown at the bottom of Home.
        var utilities = new UtilitiesPage();
        utilities.Loaded += (_, _) => PageChrome.HideTitle(utilities);
        UtilitiesFrame.Content = utilities;

        _vm.ShowUtilitiesRequested += () => UtilitiesFrame.BringIntoView();

        // Back from the notification area: the tiles stay as they were and are checked again in the background.
        App.WindowReshown += () => _ = _vm.OnWindowReshownAsync(IsVisible);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e) => await _vm.LoadAsync();
}
