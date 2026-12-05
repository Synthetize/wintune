# WinTune

A simple, AI vibe-coded program I made to speed up all the tweaks and settings I use on Windows.

It is a small WPF app (C# / .NET 10, [WPF UI](https://github.com/lepoco/wpfui)) that lets you see, apply and undo Windows optimizations from one place, reinstall your usual apps after a fresh setup, and configure a Logitech mouse without G HUB. It follows the Windows 11 look (Mica, Fluent icons, light and dark theme) and always runs as administrator, because it changes system settings. Use it at your own risk: create a restore point first (there is a button for that).

## Build and run

Double-click `build.bat`. The script:

1. installs the .NET 10 SDK with winget, if it is missing;
2. builds the program into `dist\WinTune.exe` (a single self-contained file, nothing else to install);
3. writes the result to `build.log`.

While developing, `auto-build.bat` watches `src` and rebuilds on every change: it closes WinTune if it is open, retries if the exe is still locked, and writes the result to `build-status.txt` and `build.log`.

## Features

The side menu groups the pages by goal. Every change shows an undo notice for a few seconds, and the search box in the title bar (Ctrl+F) finds optimizations, pages and functions: choosing an optimization opens its page and highlights it.

- **Home**: profile state and differences, quick actions, system checks (RAM profile, display refresh rate, activation, Secure Boot and TPM, TRIM, disk health, BIOS, temperatures, temporary files, app updates), storage per drive, manual reminders, OC notes, timed shutdown and disk cleanup.
- **Performance**, **Privacy & security**, **Personalization**: optimizations as cards with the current state, risk and restart badges and technical details (registry keys, services, commands). Filters (on, off, not as recommended, caution and advanced), "Apply recommended" with an optional restore point, one-time actions (temporary files, Windows cleanup, widgets, OneDrive).
- **Apps**
  - *Updates*: app updates with winget, ignored updates, a daily notification with the available updates (also with WinTune closed).
  - *Install*: your apps by category, search as you type, detect installed apps, custom install folders.
  - *Uninstall*, *Preinstalled*, *Startup*: installed programs, preinstalled Store apps, startup programs.
  - *Tools*: FanControl, RivaTuner Statistics Server, SpaceSniffer, LibreHardwareMonitor and more (install, start with Windows, save/restore configuration, switch profiles on the fly).
- **Updates & drivers**: Windows Update modes (on, notify only, paused, off, with expiry), driver updates from Windows Update, manufacturer pages of the detected hardware, automatic drivers on/off (also timed).
- **Devices & Macros**
  - *Mouse* (Logitech HID++, tested with the G Pro X Superlight 2): DPI and report rate, software or onboard mode, saving to the onboard profiles, button remapping on a mouse drawing (functions, keyboard keys, shortcuts, media, macros), software profiles that switch by themselves when chosen apps are running.
  - *Keyboard*: key remapping on a keyboard drawing (keys, shortcuts, media, functions, macros) with its own per-app profiles, and accented letters with a trigger key, keeping your layout. Trigger + key always types the letter; the remapping applies to the key pressed on its own.
  - *Macros*: keys, clicks, text and pauses, with recording, shared by the mouse buttons and the keyboard keys.
- **Monitoring**: live sensors (LibreHardwareMonitorLib) with before/after snapshots; crash and instability events, dump files, sfc and DISM.
- **History & restore**: log of every change with a restore button, restore points, profile (save, export, import). The exported file also carries macros, mouse and keyboard settings, WinTune settings and the saved tool configurations; on import you choose which parts to apply.
- **Settings**: theme, start with Windows, keep running in the notification area, WinTune updates.

## Credits

Part of the optimizations (`src/WinTune/Core/WinUtilTweaks.cs` and `WinUtilExtras.cs`) reuses registry values and actions from
[Chris Titus Tech's Windows Utility](https://github.com/ChrisTitusTech/winutil), released under the MIT license,
Copyright (c) 2022 CT Tech Group LLC. The file is regenerated with `tools/gen_winutil.py`.

Mouse page: Logitech HID++ protocol, documented by [Solaar](https://github.com/pwr-Solaar/Solaar) and [OpenLogi](https://github.com/AprilNEA/OpenLogi) (Apache-2.0 / MIT); WinTune has its own C# implementation. HID access: [HidSharp](https://www.zer7.com/software/hidsharp) (Apache-2.0).

Sensors: [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (MPL-2.0).

MVVM commands: [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) (MIT).

## Releases and self-update

Pushing a tag such as `v1.2.0` runs the workflow in `.github/workflows/release.yml`: it builds `WinTune.exe`, computes its SHA-256 and publishes both in a GitHub release. WinTune can look for the latest release (Settings, "WinTune updates"), verify the hash and replace itself. The version of the build is the tag without the `v`.

```
git tag v1.2.0
git push origin v1.2.0
```

## Where the data lives

Folder `%AppData%\WinTune`:

- `profile.json`: the profile (optimizations, apps, reminders, OC notes, ignored updates, driver links);
- `changes.log`: log of every change applied;
- `errors.log`: unexpected errors, if any;
- `original-services.json`: original start type of the services that were disabled, so they can be restored as they were;
- `settings.json`: app settings, mouse and keyboard profiles, macros, accented letters;
- `notifications.json`: update-notification state.

## Code layout

Everything is in `src\WinTune`:

- `Core\TweakCatalog.cs`: list of the optimizations. To add one, add an entry here.
- `Core\Tweak.cs`, `Core\TweakEngine.cs`: model and application of the optimizations.
- `Core\ProfileService.cs`: profile and comparison with the current state.
- `Core\WingetService.cs`, `Core\AppxService.cs`, `Core\StartupService.cs`, `Core\ServiceUtil.cs`: winget, preinstalled apps, startup, services.
- `Core\LogitechService.cs`, `Core\LogitechButtons.cs`, `Core\MouseButtonService.cs`, `Core\MouseProfileService.cs`: mouse over HID++, button actions, software remapping and macros, per-app profiles.
- `Core\KeyboardService.cs`, `Core\KeyboardProfileService.cs`: keyboard hook (accented letters first, then remapped keys) and keyboard profiles.
- `Core\SensorService.cs`, `Core\BackgroundUpdates.cs`, `TrayService.cs`: sensors, background update checks, tray icon.
- `Core\RestorePointService.cs`, `Core\ShutdownService.cs`, `Core\PowerUtil.cs`, `Core\ExplorerUtil.cs`: system functions.
- `ViewModels`: one view model per page (`ViewModels\Pages`, `ViewModels\Apps` for the Apps tabs) with the logic and the commands.
- `Views\Pages`: the pages in XAML; the code-behind only creates the view model and handles what needs the visual tree.
- `Views\SearchIndex.cs`, `Views\Notices.cs`, `Views\Dialogs.cs`: global search, undo notices, dialogs.

## License

[MIT](LICENSE)
