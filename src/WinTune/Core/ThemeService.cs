using System.Windows;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace WinTune.Core;

/// <summary>Applies the app theme: the one of Windows (light, dark, high contrast) or a fixed one.</summary>
public static class ThemeService
{
    public const string System = "System";
    public const string Light = "Light";
    public const string Dark = "Dark";

    public static void Apply(Window window)
    {
        string choice = AppSettings.Current.Theme;
        if (choice is Light or Dark)
        {
            SystemThemeWatcher.UnWatch(window);
            ApplicationThemeManager.Apply(choice == Light ? ApplicationTheme.Light : ApplicationTheme.Dark, WindowBackdropType.Mica, true);
            return;
        }

        ApplicationThemeManager.Apply(FromSystem(ApplicationThemeManager.GetSystemTheme()), WindowBackdropType.Mica, true);
        SystemThemeWatcher.Watch(window, WindowBackdropType.Mica, true);
    }

    private static ApplicationTheme FromSystem(SystemTheme theme) => theme switch
    {
        SystemTheme.HCWhite or SystemTheme.HCBlack or SystemTheme.HC1 or SystemTheme.HC2 => ApplicationTheme.HighContrast,
        SystemTheme.Light or SystemTheme.Sunrise or SystemTheme.Flow => ApplicationTheme.Light,
        _ => ApplicationTheme.Dark,
    };
}
