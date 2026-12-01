using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using WinTune.ViewModels;
using WinTune.ViewModels.Apps;

namespace WinTune.Views.Pages;

/// <summary>
/// Apps page. The logic lives in <see cref="AppsPageViewModel"/> and in one view model per tab
/// (Updates, Install, Uninstall, Preinstalled, Startup); here only what belongs to the view.
/// </summary>
public partial class AppPage : Page, ISectionedPage
{
    private readonly AppsPageViewModel _vm = new();

    // The event is static: the page hooks up only while visible, otherwise it would never be freed.
    private readonly Action<string> _onStartupError;

    public AppPage()
    {
        InitializeComponent();
        DataContext = _vm;
        _onStartupError = message => _vm.Startup.ReportError(message);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        StartupRowViewModel.ErrorOccurred -= _onStartupError;
        StartupRowViewModel.ErrorOccurred += _onStartupError;

        await _vm.LoadAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        StartupRowViewModel.ErrorOccurred -= _onStartupError;
    }

    /// <summary>Shows one section: Updates, Install, Uninstall, Preinstalled or Startup (the tabs of the Apps section).</summary>
    public async Task ShowSectionAsync(string section)
    {
        UpdatesPanel.Visibility = section == "Updates" ? Visibility.Visible : Visibility.Collapsed;
        InstallPanel.Visibility = section == "Install" ? Visibility.Visible : Visibility.Collapsed;
        UninstallPanel.Visibility = section == "Uninstall" ? Visibility.Visible : Visibility.Collapsed;
        PreinstalledPanel.Visibility = section == "Preinstalled" ? Visibility.Visible : Visibility.Collapsed;
        StartupPanel.Visibility = section == "Startup" ? Visibility.Visible : Visibility.Collapsed;

        await _vm.ShowSectionAsync(section);
    }

    /// <summary>Opens under the arrow the menu with the other ways to update.</summary>
    private void OnUpgradeMenuClick(object sender, RoutedEventArgs e)
    {
        if (UpgradeMenuButton.ContextMenu is ContextMenu menu)
        {
            menu.PlacementTarget = UpgradeMenuButton;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }
}
