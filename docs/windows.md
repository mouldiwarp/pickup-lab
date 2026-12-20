# Pickup Lab for Windows

The Windows 10 and 11 version of Pickup Lab is built alongside the Mac app, in the same repository, and is tested on
both with every release. It is a native
Windows app (C#/.NET, WPF), not a copy of the Mac code, and it reads and writes the **same data folder format**. You can
move a library or a backup between a Mac and a PC.

[PARITY.md](../PARITY.md) lists every feature and its status on both.
Everything else in these docs applies to both apps. This page lists only where Windows differs.

## Install

1. Download `PickupLab-Windows-x64-<version>.zip` from the release page (the same app is also there as
   `PickupLab-Windows-x64.zip`). On an Arm PC, such as a Surface Pro X or a Snapdragon laptop, download
   `PickupLab-Windows-arm64-<version>.zip` instead.
2. Unzip it anywhere you like, for example `C:\Users\<you>\Apps\Pickup Lab`, and run `PickupLab.exe`. Nothing else needs
   installing, because .NET is included.
3. The app isn't code-signed yet, so Windows SmartScreen may say "Windows protected your PC". Click **More info**, then
   **Run anyway**. Windows only asks this once per download.

## Where things are

| | Mac | Windows |
| --- | --- | --- |
| Data folder (default) | `~/Documents/Pickup Lab` | `Documents\Pickup Lab` |
| App settings | `~/Library/Application Support/PickupLab/config.json` | `%APPDATA%\PickupLab\config.json` |
| Deleted raw files go to | Trash | Recycle Bin |
| Settings | ⌘, | Ctrl+, or the gear button in the sidebar |
| Shortcuts | ⌘ | Ctrl (for example Ctrl+Shift+B exports a backup, Ctrl+Shift+I imports capture files) |
| Backups and maintenance | Settings → Maintenance, File menu | Settings → Maintenance |
| Help | Help menu / ⌘? on Mac | ? button / F1 on Windows (the ? at the bottom of the sidebar has the Help menu) |

`PICKUPLAB_CONFIG` works the same way on Windows. To try the app on a scratch library without touching your real one:

```powershell
$env:PICKUPLAB_CONFIG = "$HOME\pickuplab-demo\config.json"
.\PickupLab.exe
```

## Moving between Mac and Windows

- **Copy the data folder** to the other computer and point **Settings → Storage → Data folder** at it.
- **Export Backup** on one, then open the `.zip` on the other.

Capture files, the database, your lists and report records are the same on both. Settings in `config.json` aren't part
of the data folder, so set the device address and folders again on the new computer.

## Network

The PC must be on the same local network as the Tonefinder. The Mac's Local Network permission doesn't exist on Windows.
If sync says the device is unreachable, check the address in the sidebar status panel. Then check that Windows calls
the network **Private**: Settings → Network & internet → your connection → Network profile type.

## PDF reports

Reports are drawn with [SkiaSharp](https://github.com/mono/SkiaSharp) (MIT licence), the same drawing for the PDF and
the on-screen preview, so what you see is what prints. Charts in Windows reports are high-resolution
pictures rather than vector drawings, so they look the same on screen and when printed but don't scale endlessly.

## Not on Windows yet

- Notifications for new captures and data changes appear inside the app, not as Windows notifications.
- [PARITY.md](../PARITY.md) shows the status of every other feature.
