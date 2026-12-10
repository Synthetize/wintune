using System;
using System.Collections.Generic;
using System.Linq;
using WinTune.Core;
using WinTune.Views.Pages;

namespace WinTune.Views;

/// <summary>A result of the global search.</summary>
public sealed class SearchItem
{
    public required string Title { get; init; }

    /// <summary>Where it is, shown under the title (for example "Performance › Power").</summary>
    public required string Location { get; init; }

    /// <summary>Page to open (a tab opens its section).</summary>
    public required Type Page { get; init; }

    /// <summary>Part of the page to show (a tab of the Apps section), if any.</summary>
    public string? Part { get; init; }

    /// <summary>Optimization to highlight on its page, if the result is one.</summary>
    public string? TweakId { get; init; }

    public string Keywords { get; init; } = "";

    public string Description { get; init; } = "";

    public override string ToString() => Title;
}

/// <summary>Everything the search box can find: optimizations, sections and functions.</summary>
public static class SearchIndex
{
    private static readonly Lazy<List<SearchItem>> Items = new(Build);

    /// <summary>The best matches: every word must appear in the title, the keywords or the description.</summary>
    public static List<SearchItem> Find(string query, int max = 12)
    {
        string[] words = query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return new List<SearchItem>();
        }

        return Items.Value
            .Select(item => (Item: item, Score: Score(item, words)))
            .Where(r => r.Score > 0)
            .OrderByDescending(r => r.Score)
            .ThenBy(r => r.Item.Title.Length)
            .Take(max)
            .Select(r => r.Item)
            .ToList();
    }

    private static double Score(SearchItem item, string[] words)
    {
        string title = item.Title.ToLowerInvariant();
        string other = (item.Keywords + " " + item.Location + " " + item.Description).ToLowerInvariant();
        double score = 0;
        foreach (string word in words)
        {
            if (title.StartsWith(word, StringComparison.Ordinal))
            {
                score += 3;
            }
            else if (title.Contains(word, StringComparison.Ordinal))
            {
                score += 2;
            }
            else if (other.Contains(word, StringComparison.Ordinal))
            {
                score += 1;
            }
            else
            {
                return 0;
            }
        }

        // Sections and functions first when they match as well as an optimization.
        return item.TweakId is null ? score + 0.5 : score;
    }

    /// <summary>Page that shows the optimizations of a category.</summary>
    public static (Type Page, string Name)? PageOf(string category) => category switch
    {
        TweakCatalog.Gaming or TweakCatalog.Power or TweakCatalog.Network or TweakCatalog.SystemCategory
            or TweakCatalog.ServicesSafe or TweakCatalog.ServicesAggressive => (typeof(PerformancePage), "Performance"),
        TweakCatalog.Privacy or TweakCatalog.Browser => (typeof(PrivacyPage), "Privacy & security"),
        TweakCatalog.Appearance or TweakCatalog.FileExplorer or TweakCatalog.Taskbar => (typeof(PersonalizationPage), "Personalization"),
        _ => null,
    };

    private static List<SearchItem> Build()
    {
        var items = new List<SearchItem>();

        void Add(string title, string location, Type page, string keywords = "", string? part = null) =>
            items.Add(new SearchItem { Title = title, Location = location, Page = page, Keywords = keywords, Part = part });

        // Sections and tabs.
        Add("Home", "Section", typeof(OverviewPage), "overview dashboard checks storage reminders notes");
        Add("Performance", "Section", typeof(PerformancePage), "tweaks optimizations gaming power network services speed");
        Add("Privacy & security", "Section", typeof(PrivacyPage), "telemetry tracking advertising browser");
        Add("Personalization", "Section", typeof(PersonalizationPage), "appearance file explorer taskbar start menu look");
        Add("Apps", "Section", typeof(AppPage), "programs winget install update uninstall startup preinstalled bloatware");
        Add("Tools", "Apps", typeof(ToolPage), "programs autostart configuration backup spacesniffer");
        Add("Windows Update", "Updates & drivers", typeof(UpdatesPage), "updates pause disable notify");
        Add("Drivers", "Updates & drivers", typeof(DriverPage), "hardware gpu nvidia amd intel chipset manufacturer");
        Add("Mouse", "Devices & Macros", typeof(LogitechPage), "logitech hid++ superlight g pro");
        Add("Keyboard", "Devices & Macros", typeof(KeyboardPage), "accented letters layout altgr remap keys profiles");
        Add("Sensors", "Monitoring", typeof(SensorsPage), "temperature clock fan voltage load power cpu gpu");
        Add("Diagnostics", "Monitoring", typeof(DiagnosticsPage), "events crash blue screen bsod errors reliability");
        Add("History & restore", "Section", typeof(HistoryPage), "changes undo log profile restore point");
        Add("Settings", "Section", typeof(SettingsPage), "theme dark light startup tray about version");

        // Functions.
        Add("Create a restore point", "History & restore", typeof(HistoryPage), "system restore backup");
        Add("Import or export the profile", "History & restore", typeof(HistoryPage), "profile backup json reinstall");
        Add("Undo a change", "History & restore", typeof(HistoryPage), "history revert log");
        Add("Scheduled shutdown", "Home", typeof(UtilitiesPage), "timer shut down restart sleep later");
        Add("Clean temporary files", "Home", typeof(UtilitiesPage), "disk cleanup temp free space recycle bin");
        Add("Disk cleanup", "Home", typeof(UtilitiesPage), "clean temp free space");
        Add("Reminders and OC notes", "Home", typeof(OverviewPage), "bios xmp expo pbo curve optimizer notes");
        Add("App updates", "Apps › Updates", typeof(AppPage), "upgrade winget update programs", "Updates");
        Add("Install apps", "Apps › Install", typeof(AppPage), "winget search install programs", "Install");
        Add("Uninstall apps", "Apps › Uninstall", typeof(AppPage), "remove programs", "Uninstall");
        Add("Startup apps", "Apps › Startup", typeof(AppPage), "autostart boot sign in", "Startup");
        Add("Preinstalled apps", "Apps › Preinstalled", typeof(AppPage), "bloatware store apps appx debloat", "Preinstalled");
        Add("Pause Windows Update", "Updates & drivers", typeof(UpdatesPage), "updates disable suspend");
        Add("Automatic drivers", "Updates & drivers", typeof(UpdatesPage), "windows update drivers block");
        Add("Mouse DPI", "Devices & Macros › Mouse", typeof(LogitechPage), "sensitivity cpi speed");
        Add("Mouse report rate", "Devices & Macros › Mouse", typeof(LogitechPage), "polling rate hz 1000 8000");
        Add("Mouse buttons", "Devices & Macros › Mouse", typeof(LogitechPage), "remap button assign keys");
        Add("Macros", "Devices & Macros", typeof(MacrosPage), "record keys sequence mouse keyboard clicks");
        Add("OpenMouse", "Devices & Macros › Mouse", typeof(OpenMousePage), "gaming mouse dpi polling rate razer pulsar endgame webhid");
        Add("Software profiles", "Devices & Macros › Mouse", typeof(LogitechPage), "per app game profile switch");
        Add("Accented letters", "Devices & Macros › Keyboard", typeof(KeyboardPage), "à è é ì ò ù altgr us keyboard");
        Add("Key remapping", "Devices & Macros › Keyboard", typeof(KeyboardPage), "remap keys caps lock shortcut rebind swap");
        Add("Keyboard profiles", "Devices & Macros › Keyboard", typeof(KeyboardPage), "per app game profile switch keys");
        Add("Temperatures", "Monitoring › Sensors", typeof(SensorsPage), "cpu gpu heat fans");
        Add("Blue screens", "Monitoring › Diagnostics", typeof(DiagnosticsPage), "bsod crash dump minidump");
        Add("Check system files (sfc)", "Monitoring › Diagnostics", typeof(DiagnosticsPage), "repair corrupted dism");
        Add("App theme", "Settings", typeof(SettingsPage), "dark light mode high contrast");
        Add("Start WinTune with Windows", "Settings", typeof(SettingsPage), "startup autostart tray");
        Add("WinTune updates", "Settings", typeof(SettingsPage), "new version release github");

        // Optimizations.
        foreach (Tweak tweak in TweakCatalog.All.Where(t => !t.Hidden))
        {
            if (PageOf(tweak.Category) is (Type page, string name))
            {
                items.Add(new SearchItem
                {
                    Title = tweak.Title,
                    Location = name + " › " + tweak.Category,
                    Page = page,
                    TweakId = tweak.Id,
                    Description = tweak.Description,
                });
            }
        }

        return items;
    }
}
