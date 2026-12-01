using System;
using System.Collections.ObjectModel;
using System.Windows;
using WinTune.Core;

namespace WinTune.ViewModels.Apps;

/// <summary>Startup tab: the programs that start with Windows.</summary>
public sealed class StartupSectionViewModel : ObservableObject
{
    private readonly AppsPageViewModel _page;
    private string _status = "";

    public StartupSectionViewModel(AppsPageViewModel page)
    {
        _page = page;
    }

    public ObservableCollection<StartupRowViewModel> Rows { get; } = new();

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

    public void Load()
    {
        Rows.Clear();
        try
        {
            foreach (StartupEntry entry in StartupService.List())
            {
                Rows.Add(new StartupRowViewModel(entry));
            }

            Status = Rows.Count == 0 ? "No startup program found." : "";
        }
        catch (Exception ex)
        {
            Status = "Could not read the startup programs: " + ex.Message;
        }
    }

    /// <summary>A switch could not be changed (the rows report it through a static event).</summary>
    public void ReportError(string message) => _page.ShowMessage("Change failed", message, Wpf.Ui.Controls.InfoBarSeverity.Error);
}
