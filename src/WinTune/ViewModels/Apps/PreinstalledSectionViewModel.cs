using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.Input;
using WinTune.Core;
using WinTune.Views;
using Wpf.Ui.Controls;

namespace WinTune.ViewModels.Apps;

/// <summary>Preinstalled tab: the Store apps that come with Windows and can be removed.</summary>
public sealed partial class PreinstalledSectionViewModel : ObservableObject
{
    private readonly AppsPageViewModel _page;
    private string _status = "";
    private bool _busy;

    public PreinstalledSectionViewModel(AppsPageViewModel page)
    {
        _page = page;
    }

    public ObservableCollection<BloatRowViewModel> Rows { get; } = new();

    public string Status
    {
        get => _status;
        private set
        {
            _status = value;
            Raise();
            Raise(nameof(StatusVisibility));
        }
    }

    public Visibility StatusVisibility => _status.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    public bool IsIdle => !_busy;

    public Visibility BusyVisibility => _busy ? Visibility.Visible : Visibility.Collapsed;

    private void SetBusy(bool busy)
    {
        _busy = busy;
        Raise(nameof(IsIdle));
        Raise(nameof(BusyVisibility));
    }

    public async Task LoadAsync()
    {
        Status = "Reading installed apps...";
        Rows.Clear();

        HashSet<string>? installed = await AppxService.GetInstalledAsync();
        if (installed is null)
        {
            Status = "Could not read the installed apps.";
            return;
        }

        foreach (BloatApp app in AppxService.Known.Where(a => installed.Contains(a.Package)))
        {
            Rows.Add(new BloatRowViewModel(app));
        }

        Status = Rows.Count == 0 ? "None of the known preinstalled apps is present on this PC." : "";
    }

    [RelayCommand]
    private void SelectRecommended()
    {
        foreach (BloatRowViewModel row in Rows)
        {
            row.IsSelected = row.App.Recommended;
        }
    }

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (BloatRowViewModel row in Rows)
        {
            row.IsSelected = false;
        }
    }

    [RelayCommand]
    private async Task RemoveAsync()
    {
        List<BloatRowViewModel> targets = Rows.Where(b => b.IsSelected).ToList();
        if (targets.Count == 0)
        {
            _page.ShowMessage("No app selected", "Tick the apps to remove.", InfoBarSeverity.Informational);
            return;
        }

        bool confirmed = await Dialogs.ConfirmAsync(
            "Remove " + targets.Count + " apps?",
            string.Join("\n", targets.Take(15).Select(t => "•  " + t.Name))
                + (targets.Count > 15 ? "\n... and " + (targets.Count - 15) : "")
                + "\n\nThey can be reinstalled from the Microsoft Store.",
            "Remove");

        if (!confirmed)
        {
            return;
        }

        SetBusy(true);
        try
        {
            List<string> errors = await AppxService.RemoveAsync(targets.Select(t => t.Package));

            foreach (BloatRowViewModel row in targets)
            {
                TweakEngine.LogChange("preinstalledApp." + row.Package, "present", "removal requested");
            }

            await LoadAsync();

            if (errors.Count == 0)
            {
                _page.ShowMessage("Apps removed", targets.Count + " apps removed.", InfoBarSeverity.Success);
            }
            else
            {
                _page.ShowMessage("Some apps were not removed", string.Join("\n", errors), InfoBarSeverity.Warning);
            }
        }
        catch (Exception ex)
        {
            _page.ShowMessage("Removal failed", ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }
}
