# ScreenSwitch

A lightweight Windows tray application that switches between display and audio
profiles in one click, with a global hotkey or from a desktop shortcut.

Built for setups where one PC drives screens in different rooms (for example a
desk monitor and a living-room TV) and switching with Win+P, display settings
and sound settings every time is tedious.

## Features

- Save the current setup as a profile: active screens, resolution, refresh rate,
  position, primary screen and HDR state
- Save the default audio output with each profile
- Switch from the tray menu, a global hotkey or a desktop shortcut
- Optional start with Windows
- No installer and no dependencies: a single executable using the .NET Framework
  4.8 included in Windows 10 and 11

## Requirements

- Windows 10 or Windows 11
- To build from source: the [.NET SDK](https://dotnet.microsoft.com/download) (6.0 or later)

## Installation

### Build from source (recommended)

```
git clone https://github.com/artdrou/ScreenSwitch.git
cd ScreenSwitch
dotnet build src/ScreenSwitch.csproj -c Release
```

The executable is created at `src/bin/Release/net48/ScreenSwitch.exe`. Copy it to a
permanent location, for example `C:\Tools\ScreenSwitch\`.

A locally built executable does not trigger the Windows SmartScreen warning.

### Download a build

Download `ScreenSwitch.exe` from the latest build in the **Actions** tab, or from
**Releases**. The executable is not code-signed, so Windows will warn on first launch.
To remove the warning, right-click the file, open **Properties**, check **Unblock**
and click **OK**.

## Usage

1. Configure your displays and audio output for the first setup using Windows settings.
2. Click the ScreenSwitch tray icon and select **Save current setup**. Name the profile.
3. Repeat for each setup.
4. Open **Settings** from the tray menu to assign hotkeys, create desktop shortcuts
   and enable start with Windows.

To switch, select a profile in the tray menu, press its hotkey or open its shortcut.
Make sure every screen and audio device used by the profile is powered on first.

Shortcuts can also be created manually:

```
ScreenSwitch.exe --apply "Profile name"
```

Profiles are stored in `%APPDATA%\ScreenSwitch\profiles.json`.

## Releases

Pushing a version tag builds the executable and publishes it as a GitHub release:

```
git tag v1.0.0
git push origin v1.0.0
```

## Project structure

| File | Purpose |
|---|---|
| `src/DisplayConfig.cs` | Capture and restore display configuration and HDR state |
| `src/Audio.cs` | Enumerate audio outputs and set the default device |
| `src/TrayApp.cs` | Tray icon, menu, hotkeys and profile switching |
| `src/SettingsForm.cs` | Settings window |
| `src/Native.cs` | Hotkey registration, shortcuts, startup entry, single instance |
| `src/Profiles.cs` | Profile model and storage |

## License

Released under the [MIT License](LICENSE).
