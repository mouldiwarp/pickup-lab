# Getting started

## Requirements

- A Mac running **macOS 15 (Sequoia) or later**, Apple Silicon or Intel, or a PC running **Windows 10 or 11** (see [Windows](windows.md))
- A Tonefinder analyser on the same local network as the computer

## Install

1. Download `PickupLab.zip` from the [latest release](https://github.com/mouldiwarp/pickup-lab/releases/latest).
2. Double-click it to unzip, then drag **Pickup Lab.app** to your Applications folder.
3. Open it. Release builds are signed with a Developer ID and notarised by Apple, so macOS opens them without a security warning.

On Windows, follow [Install on Windows](windows.md#install) instead. To build it yourself, see [Building and contributing](building.md).

## First run

1. Open **Settings** (⌘, on a Mac, Ctrl+, or the gear in the sidebar on Windows) → **Device**.
2. Enter the analyser's IP address. The Tonefinder shows it on its screen when it joins your Wi-Fi. Leave the port at 80 unless you know otherwise.
3. Press **Test connection**. You should see the number of files on the device.
4. Close Settings and press **Sync now** at the bottom of the sidebar.

Until then the library shows the built-in [sample pickups](user-guide.md#sample-pickups) from the Tonefinder reference library, marked **SAMPLE**. Archive them from **Hidden & Archived** whenever you like.

The first sync downloads every capture on the analyser. After that, only new or changed files are fetched.

By default your data goes to `~/Documents/Pickup Lab` (`Documents\Pickup Lab` on Windows). You can change this in **Settings → Storage** before or after the first sync.

## macOS permissions

This section is for the Mac only; Windows doesn't ask for these. macOS asks for two permissions the first time they are needed. Allow both.

| Prompt | Why |
| --- | --- |
| **Find devices on your local network** | Needed to reach the analyser. Without it, sync reports that the device is unreachable. |
| **Access files in your Documents folder** | Only asked if your data folder is inside Documents (the default). |

If you deny Local Network access, macOS will not ask again. Press **Allow network access…** in the sidebar, or go to **Settings → Device → macOS permission**, and Pickup Lab opens the right System Settings page for you. See [Troubleshooting](troubleshooting.md).

## The window

![Sidebar and Library](images/library.png)

- **Pickups:** Library, Bulk Edit, Compare, Reports, Hidden & Archived
- **Explore:** Tone Map, Find Similar, Sound Target, Load Simulator, Pickup Pairing
- **Device:** Device Files, Sync Log
- **Status panel** (bottom of the sidebar): device address (click it to change the address or port, test it and sync), the Tonefinder's software version, result of the last check, when the next check is due, the **Sync now** button and the number of captures in your library.

## Help

The help pages, these documents, are built into the app, so they work without an internet connection.

- **Help menu → Pickup Lab Help** (⌘?) opens the contents. On Windows, press the **?** button at the bottom of the sidebar, next to the gear.
- **Help for This Page** opens the help for the page you're on. Every page also has a **?** button: in the toolbar on a Mac, at the top right on Windows. On Windows, **F1** does the same.
- **Search Help…** puts the cursor in the help's search box. **Release Notes** and **Troubleshooting** open those pages.
- In Settings, the **?** at the bottom opens the help for the tab that's showing.
- **Open in Browser** shows the page you're reading in your web browser. Links to websites open in your browser too.
- **Online Documentation** and **Report a Problem…** open this project's pages on GitHub.
- **About Pickup Lab** shows the version you're running and who makes the app. On a Mac it's in the **Pickup Lab** menu; on Windows it's in the **?** menu.

Next: the [User guide](user-guide.md).
