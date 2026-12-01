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

namespace WinTune.ViewModels;

/// <summary>
/// Drivers page: driver updates offered by Windows Update, the manufacturer pages of the hardware,
/// and automatic drivers on or off.
/// </summary>
public sealed partial class DriverPageViewModel : PageViewModel
{
    private bool _hardwareLoaded;
    private bool _busy;
    private string _scanStatus = "Not checked yet.";
    private string _autoState = "";
    private bool _blocked;

    public DriverPageViewModel()
    {
        Duration = new DurationChoiceViewModel(
            new[]
            {
                DurationChoiceViewModel.NoExpiry,
                DurationChoiceViewModel.Months(1),
                DurationChoiceViewModel.Months(2),
                DurationChoiceViewModel.Months(3),
                DurationChoiceViewModel.UntilDate,
            },
            "none");

        Offers.CollectionChanged += (_, _) => Raise(nameof(CanInstall));
    }

    public ObservableCollection<DriverRowViewModel> Hardware { get; } = new();

    public ObservableCollection<DriverOfferRowViewModel> Offers { get; } = new();

    public DurationChoiceViewModel Duration { get; }

    public void Load()
    {
        try
        {
            // If the expiry has passed and the scheduled task did not run, the drivers are turned back on here.
            DriverUpdateService.EnforceExpiry();
        }
        catch
        {
            // The state shown below will tell the real situation anyway.
        }

        RefreshAutoState();

        if (!_hardwareLoaded)
        {
            _hardwareLoaded = true;
            LoadHardware();
        }
    }

    // ---------- Automatic drivers ----------

    public string AutoState { get => _autoState; private set { _autoState = value; Raise(); } }

    public bool IsBlocked { get => _blocked; private set { _blocked = value; Raise(); Raise(nameof(BlockLabel)); } }

    public string BlockLabel => _blocked ? "Change duration" : "Turn off automatic drivers";

    private void RefreshAutoState()
    {
        bool blocked;
        DateTime? until;

        try
        {
            blocked = DriverUpdateService.IsBlocked;
            until = DriverUpdateService.BlockedUntil;
        }
        catch (Exception ex)
        {
            AutoState = "State could not be read: " + ex.Message;
            return;
        }

        if (!blocked)
        {
            AutoState = "Enabled: Windows Update installs and updates drivers.";
        }
        else if (until.HasValue)
        {
            int days = Math.Max(0, (int)Math.Ceiling((until.Value - DateTime.Now).TotalDays));
            AutoState = "Disabled until " + until.Value.ToString("dd/MM/yyyy")
                + (days == 1 ? " (1 day left)." : " (" + days + " days left).");
        }
        else
        {
            AutoState = "Disabled with no expiry.";
        }

        IsBlocked = blocked;
    }

    [RelayCommand]
    private void Block()
    {
        if (!Duration.TryResolve(out DateTime? until, out string error))
        {
            ShowMessage("Invalid duration", error, InfoBarSeverity.Warning);
            return;
        }

        try
        {
            DriverUpdateService.Block(until);
            ShowMessage(
                "Automatic drivers turned off",
                until.HasValue ? "They turn back on by themselves on " + until.Value.ToString("dd/MM/yyyy") + "." : "",
                InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ShowMessage("Change failed", ex.Message, InfoBarSeverity.Error);
        }

        RefreshAutoState();
    }

    [RelayCommand]
    private void Unblock()
    {
        try
        {
            DriverUpdateService.Unblock();
            ShowMessage("Automatic drivers turned back on", "", InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ShowMessage("Change failed", ex.Message, InfoBarSeverity.Error);
        }

        RefreshAutoState();
    }

    // ---------- Driver updates (Windows Update) ----------

    public string ScanStatus { get => _scanStatus; private set { _scanStatus = value; Raise(); } }

    public bool IsIdle => !_busy;

    public bool CanInstall => !_busy && Offers.Count > 0;

    public Visibility BusyVisibility => _busy ? Visibility.Visible : Visibility.Collapsed;

    private void SetBusy(bool busy, string status)
    {
        _busy = busy;
        ScanStatus = status;
        Raise(nameof(IsIdle));
        Raise(nameof(CanInstall));
        Raise(nameof(BusyVisibility));
    }

    [RelayCommand]
    private async Task ScanAsync()
    {
        if (_busy)
        {
            return;
        }

        SetBusy(true, "Checking Windows Update. This can take a minute or two...");
        Offers.Clear();

        (List<DriverOffer> offers, string? error) = await DriverScanService.ScanAsync();

        foreach (DriverOffer offer in offers)
        {
            Offers.Add(new DriverOfferRowViewModel(offer));
        }

        if (error is not null)
        {
            SetBusy(false, "Could not check: " + error);
        }
        else if (offers.Count == 0)
        {
            SetBusy(false, "No newer drivers found: the installed ones are up to date for Windows Update.");
        }
        else
        {
            SetBusy(false, offers.Count + (offers.Count == 1 ? " driver available." : " drivers available."));
        }
    }

    [RelayCommand]
    private async Task InstallAsync()
    {
        if (_busy)
        {
            return;
        }

        List<DriverOfferRowViewModel> targets = Offers.Where(o => o.IsSelected).ToList();
        if (targets.Count == 0)
        {
            ShowMessage("No driver selected", "Tick the drivers to install.", InfoBarSeverity.Informational);
            return;
        }

        string list = string.Join("\n", targets.Take(15).Select(t => "•  " + t.Title));
        if (targets.Count > 15)
        {
            list += "\n... and " + (targets.Count - 15);
        }

        bool confirmed = await Dialogs.ConfirmAsync(
            "Install " + targets.Count + " drivers?",
            list + "\n\nThe screen may flicker and some drivers ask for a restart. A restore point is recommended.",
            "Install");

        if (!confirmed)
        {
            return;
        }

        foreach (DriverOfferRowViewModel row in targets)
        {
            row.Status = "Queued";
        }

        SetBusy(true, "Downloading and installing " + targets.Count + " drivers. Do not turn off the PC...");

        (List<DriverInstallResult> results, string? error) = await DriverScanService.InstallAsync(targets.Select(t => t.Id));

        bool restart = false;
        int ok = 0;
        foreach (DriverOfferRowViewModel row in targets)
        {
            DriverInstallResult? result = results.FirstOrDefault(r => string.Equals(r.Id, row.Id, StringComparison.OrdinalIgnoreCase));
            if (result is null)
            {
                row.Status = error ?? "Not installed";
                TweakEngine.LogChange("driver." + row.Id, "install", "failed: " + (error ?? "not found"));
                continue;
            }

            row.Status = result.Message + (result.RebootRequired ? " (restart needed)" : "");
            restart |= result.RebootRequired;
            if (result.Ok)
            {
                ok++;
                row.IsSelected = false;
            }

            TweakEngine.LogChange("driver." + row.Id, "install", result.Ok ? "succeeded" : "failed: " + result.Message);
        }

        SetBusy(false, ok + " of " + targets.Count + " installed." + (restart ? " Restart the PC to finish." : ""));

        if (error is not null)
        {
            ShowMessage("Installation failed", error, InfoBarSeverity.Error);
        }
        else if (ok == targets.Count)
        {
            ShowMessage(
                "Drivers installed",
                restart ? "Restart the PC to finish the installation." : "Nothing else to do.",
                InfoBarSeverity.Success);
        }
        else
        {
            ShowMessage("Some drivers were not installed", "The reason is next to each driver.", InfoBarSeverity.Warning);
        }
    }

    // ---------- Hardware and links ----------

    [RelayCommand]
    private void Detect()
    {
        LoadHardware();
        HideMessage();
    }

    private void LoadHardware()
    {
        Hardware.Clear();

        try
        {
            Profile? profile = TryLoadProfile();

            foreach (HardwareComponent component in HardwareService.Detect())
            {
                string? custom = null;
                profile?.DriverLinks.TryGetValue(component.Key, out custom);
                Hardware.Add(new DriverRowViewModel(component, custom));
            }
        }
        catch (Exception ex)
        {
            ShowMessage("Detection failed", ex.Message, InfoBarSeverity.Error);
        }
    }

    [RelayCommand]
    private void OpenLink(DriverRowViewModel? row)
    {
        if (row is null)
        {
            return;
        }

        try
        {
            UrlUtil.Open(row.Link);
        }
        catch (Exception ex)
        {
            ShowMessage("Could not open the link", ex.Message, InfoBarSeverity.Error);
        }
    }

    [RelayCommand]
    private async Task EditLinkAsync(DriverRowViewModel? row)
    {
        if (row is null)
        {
            return;
        }

        string? text = await Dialogs.PromptAsync(
            "Driver link",
            row.Type + ": " + row.Model + "\n\nPaste the address of the driver page. Leave it empty to go back to the default link.",
            row.Link);

        if (text is null)
        {
            return;
        }

        if (text.Length > 0 && !UrlUtil.IsWebLink(text))
        {
            ShowMessage("Invalid address", "The link must start with http:// or https://.", InfoBarSeverity.Warning);
            return;
        }

        // Putting the default link back is the same as having no custom link.
        bool isDefault = text.Length == 0 || string.Equals(text, row.Component.DefaultLink, StringComparison.OrdinalIgnoreCase);

        try
        {
            Profile profile = TryLoadProfile() ?? new Profile();
            if (isDefault)
            {
                profile.DriverLinks.Remove(row.Component.Key);
            }
            else
            {
                profile.DriverLinks[row.Component.Key] = text;
            }

            ProfileService.Save(profile);
            row.SetCustomLink(isDefault ? null : text);
            HideMessage();
        }
        catch (Exception ex)
        {
            ShowMessage("Saving failed", ex.Message, InfoBarSeverity.Error);
        }
    }

    private static Profile? TryLoadProfile()
    {
        try
        {
            return ProfileService.Load();
        }
        catch
        {
            // An unreadable profile is treated as missing.
            return null;
        }
    }
}
