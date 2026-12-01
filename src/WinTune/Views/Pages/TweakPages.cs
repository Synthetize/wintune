using WinTune.Core;

namespace WinTune.Views.Pages;

/// <summary>Speed and responsiveness: games, power, network and services.</summary>
public sealed class PerformancePage : OptimizationsPage
{
    public PerformancePage()
        : base(
            "Performance",
            "Games, power, network and services. Each switch shows the current state and can be undone.",
            new[]
            {
                TweakCatalog.Gaming, TweakCatalog.Power, TweakCatalog.Network, TweakCatalog.SystemCategory,
                TweakCatalog.ServicesSafe, TweakCatalog.ServicesAggressive,
            },
            showActions: true)
    {
    }
}

/// <summary>What Windows and the browser send and collect.</summary>
public sealed class PrivacyPage : OptimizationsPage
{
    public PrivacyPage()
        : base(
            "Privacy & security",
            "Telemetry, advertising and what the browser shares. Each switch shows the current state and can be undone.",
            new[] { TweakCatalog.Privacy, TweakCatalog.Browser },
            showActions: false)
    {
    }
}

/// <summary>How Windows looks: appearance, File Explorer, taskbar and Start.</summary>
public sealed class PersonalizationPage : OptimizationsPage
{
    public PersonalizationPage()
        : base(
            "Personalization",
            "Appearance, File Explorer, taskbar and Start. Each switch shows the current state and can be undone.",
            new[] { TweakCatalog.Appearance, TweakCatalog.FileExplorer, TweakCatalog.Taskbar },
            showActions: false)
    {
    }
}
