# Pickup Lab

A native app for macOS and Windows, for guitar pickup makers who measure their pickups with a **Tonefinder** analyser.
It pulls new capture files off the analyser over your local network, keeps untouched backups of every raw file,
and gives you a searchable library, side-by-side comparisons, some creative exploration tools and a
branded PDF report you can ship with a build.

> Pickup Lab is made by GM Guitars in collaboration with [Tonewinder](https://tonewinder.es/), the makers of the Tonefinder. It is free and open source.

## Documentation

Full documentation is in [docs/](docs/README.md):

- [Getting started](docs/getting-started.md): install, connect to the analyser, first sync
- [User guide](docs/user-guide.md): library, pickup details, Bulk Edit, Compare, reports, explore tools
- [Load Simulator](docs/load-simulator.md): the guitar circuit model and treble bleed networks
- [Device and sync](docs/device-and-sync.md): what the app sends to the analyser, and deleting files
- [Windows](docs/windows.md): installing on Windows 10/11 and where it differs
- [Settings](docs/settings.md) · [Data and files](docs/data-and-files.md) · [Troubleshooting](docs/troubleshooting.md)
- [Building from source](docs/building.md) · [Changelog](CHANGELOG.md)
- [Contributing with an AI assistant](COLLABORATORS.md): instructions for you and your AI tool

![Library](docs/images/library.png)

## Download

On a Mac, download `PickupLab-<version>.zip` (also attached as `PickupLab.zip`) from the [latest release](https://github.com/mouldiwarp/pickup-lab/releases/latest), unzip it and drag **Pickup Lab** to Applications. It's signed and notarised, and needs macOS 15 or later.

On Windows 10 or 11, download `PickupLab-Windows-x64-<version>.zip` (or `PickupLab-Windows-arm64-<version>.zip` on an Arm PC) from the same release; see [Windows](docs/windows.md). Both apps read and write the same data folder, so a library or backup moves between a Mac and a PC.

## Features

- **Sync.** While the app is open it checks the analyser on a timer (default every 10 minutes) and when it launches. Only files that are new or changed are downloaded. A full checksum check runs every 24 hours (configurable) to catch edits that kept the same size. Changed copies of captures you already have are held on an **Updates** page with a "Data change detected… Accept update?" prompt; accepted ones become new versions, never overwriting anything.
- **Device Files.** See what's on the analyser, whether each file has a verified local backup, and delete files from the device once they're safely copied.
- **Hide and archive.** Take pickups out of the library without losing anything; bring them back from the Hidden & Archived page.
- **Backup files.** Export the whole library, raw captures included, to one date-stamped `.zip`. Import a backup into any library, with a side-by-side review of conflicting edits before anything changes.
- **Delete from library.** From the Hidden & Archived page, permanently remove pickups and their captures. A backup is taken first, raw files are kept unless you choose to move them to the Trash, and a later sync or rebuild won't bring them back. Importing the raw file by hand restores a capture.
- **Bulk Edit.** A table of every pickup's editable details (name, status, maker, model, serial, guitar and construction fields), with "set on selected" for changing many at once, and spreadsheet-style sorting by clicking any column title. Construction fields the analyser filled in can be overridden; measured values are shown with a lock and can't be changed, here or on the pickup page.
- **Library.** A card per pickup with a mini frequency response, Tone DNA radar and key figures, sortable by date, name, construction, any measured value or Tone DNA axis.
  - Filter by bench or in-guitar, pickup type, position, magnet and wire gauge.
  - Query bar for metric ranges, e.g. `humbucker L>5 R<9k fres:2k-3k bright>=50 alnico`.
- **In-guitar captures are highlighted.** Files named `G_…` (configurable), or flagged by the device as a guitar test, get an amber badge. They are always treated as loaded.
- **Pickup detail.**
  - Loaded and unloaded Bode plots, all metrics with units, and test-integrity chips.
  - Construction fields from standardised, editable dropdowns.
  - Capture history.
- **Compare.** Up to 6 pickups, with options to normalise at 1 kHz and show the difference against a reference.
- **Explore.**
  - **Tone Map:** any metric against any other.
  - **Find Similar:** curve and metric distance.
  - **Sound Target:** rank pickups against DNA sliders.
  - **Load Simulator:** an RLC model with cable, pots, tone cap and amp input. The volume pot is modelled as an audio-taper divider, with optional treble bleed networks across it: capacitor only, capacitor + resistor in series (Kinman style), or series resistor + capacitor with a resistor across it (Fender American Professional style), each with typical values. The Y axis stays fixed while you change values.
  - **Pickup Pairing:** suggests matched neck / bridge pairs, or neck / middle / bridge sets.
- **Batch measurement.** With Tonefinder software TF_43 (Direct Control 3.0.2) or later, start measurements from your computer and check a run of pickups against a reference, with PASS / FAIL, retests and a report on the batch.
- **Labels and certificates.** Box labels with a QR code on Avery sheets, and a certificate for each pickup.
- **Reports.** 1–10 pickups, exported as an A4 or US Letter PDF. Includes a cover, a page per pickup (with a key-figures table: unloaded, loaded and in-guitar resonant peak, peak boost and Q, plus DC resistance and inductance), a comparison, an "in a typical guitar" model and a glossary. Company name, logo, footer and sign-off are set in Settings. Every export gets its own date-and-time-stamped file.
- **Estimated Tone DNA.** When the analyser leaves the Tone DNA ratings blank, they are estimated from the measured response and clearly marked "est.".

## Device safety

Syncing only reads from the analyser. The app is limited to these requests:

- `GET /serverFiles`: the file list
- `GET /<name>.txt`: a single capture file
- `POST /delete` with one file name: used only from the Device Files page or when you clean up batches, after you confirm, and only for files whose local copy has been checked byte for byte against the capture's hash. The device is re-listed afterwards to confirm the file has gone.
- `GET /pickupLab/control`, `POST /pickupLab/start` and `POST /pickupLab/ack`: Tonefinder's own Direct Control commands, for measurements you start from the app. A start is sent once and never repeated.
- `GET /firmware_status`: which software an older Tonefinder has.
- `POST /update`: installing new Tonefinder software, only when you press **Update device** and confirm. Only the exact file whose checksum is built into the app is ever sent, and it's sent once.

Pickup Lab never sends anything else, so the device's reset and date-sync pages are never used.

The analyser's web login is checked only in the browser, so Pickup Lab sends no credentials.

Some capture names contain `#` (e.g. `GIBSON_BURST2_#1.txt`). The device only serves these when `#` is sent literally, so Pickup Lab speaks plain HTTP/1.0 over a socket instead of using URL APIs.

## Requirements

- Mac: macOS 15 or later (Apple silicon or Intel)
- Windows: Windows 10 or 11, 64-bit (x64 or Arm)
- To build the Mac app: Xcode 26 / Swift 6.2. To build the Windows app: the .NET 10 SDK

## Build and run

For Windows, see [Building from source](docs/building.md). On a Mac:

```sh
swift build                 # debug build
swift test                  # unit tests (no device needed)
scripts/build-app.sh        # universal, ad-hoc signed app in dist/Pickup Lab.app
open "dist/Pickup Lab.app"
```

On first run, open **Settings (⌘,) > Device** and enter the analyser's IP address (shown on its screen), then press **Sync now**.

macOS will ask for two permissions:
- **Documents** access, if your data folder is in Documents
- **Local Network** access, needed to reach the analyser

If sync reports that the device isn't reachable because of local network access, press **Allow network access…** in the sidebar (or **Settings > Device > Check / ask macOS**). It asks macOS for permission, or opens **System Settings > Privacy & Security > Local Network** if it was blocked before.

Ad-hoc signed builds get a new identity on every build, so macOS may ask for these permissions again after each rebuild. Signing with a stable identity (below) avoids that.

Optional live checks against a real device or data folder (read-only):

```sh
PICKUPLAB_LIVE_HOST=192.168.1.50 PICKUPLAB_LIVE_DATA="~/Documents/Pickup Lab" swift test --filter Live
```

## Settings

| Tab | What you can set |
| --- | --- |
| Storage | Data folder, plus optional separate raw, reports and backups folders; number of backups to keep |
| Device | Address, port, test connection, timeouts, retries, delay between downloads, auto-sync interval, full check interval, ask before applying changed files, sync on launch, notifications |
| Captures | In-guitar name prefixes, whether to trust the device's guitar-test flag, re-apply the rule |
| Reports | Company name, logo, footer, sign-off, paper size, open the PDF after export |
| Load model | Default cable capacitance, pots, tone cap and amp input for the "typical guitar" model |
| Dropdowns | Edit the construction lists: add, rename, reorder, archive, aliases for device values |
| Maintenance | Export or import a backup file, import `.txt` files, rebuild from raw backups, restore a snapshot |

App settings are stored in `~/Library/Application Support/PickupLab/config.json`. Everything else lives in the data folder. Set `PICKUPLAB_CONFIG` to use a different settings file.

## Data layout

Default data folder: `~/Documents/Pickup Lab`

```
raw/YYYY-MM-DD/NAME__<sha8>.txt   untouched copies of every downloaded file
db/captures.json                  parsed captures (can be rebuilt from raw/)
db/pickups.json                   your pickups: grouping, construction details, notes, tags
db/sync-log.json                  one entry per sync
db/updates.json                   changed files waiting for you, ignored versions, last full check
incoming/NAME__<sha8>.txt         changed files from the device, until you accept them
config/options.json               dropdown lists and aliases
reports/*.pdf, reports/specs/     exported reports and the details used to make them
backups/db-<timestamp>/           snapshot of db/ and config/ before each change
```

All files are plain JSON written atomically.

## Signing and notarisation

To distribute outside your own Mac you need an Apple Developer account and a **Developer ID Application** certificate.

```sh
# one-off: store notary credentials in the keychain
xcrun notarytool store-credentials pickuplab --apple-id <apple-id> --team-id <TEAMID>

# sign with hardened runtime, notarise and staple
SIGN_IDENTITY="Developer ID Application: <Name> (<TEAMID>)" \
NOTARY_PROFILE=pickuplab \
BUNDLE_ID=com.yourdomain.pickuplab \
VERSION=3.1.0 \
scripts/build-app.sh
```

To sign every local build the same way without typing it, put the settings in `scripts/local.env` (git-ignored):

```sh
SIGN_IDENTITY=<certificate name or SHA-1 from `security find-identity -v -p codesigning`>
NOTARY_PROFILE=pickuplab   # optional: a notarytool keychain profile, or an API key:
NOTARY_KEY_PATH=~/path/AuthKey_XXXXXXXXXX.p8
NOTARY_KEY_ID=XXXXXXXXXX
NOTARY_ISSUER_ID=<App Store Connect issuer UUID>
```

A stable signature also means macOS remembers the Documents and Local Network permissions between builds.

Set `NOTARIZE=0` for a quick local build that skips notarisation.

This produces a stapled `dist/Pickup Lab.app` and `dist/PickupLab-<version>.zip` ready to publish (e.g. as a GitHub release).

The app icon is `Resources/AppIcon.png`, drawn by `swift scripts/make-icon.swift`. Set `ICON=path/to/1024px.png` to use a different one.

The app is not sandboxed, so it can use data folders anywhere you choose. For the Mac App Store you would enable App Sandbox with `network.client` and `files.user-selected.read-write`. You would also store security-scoped bookmarks for custom folders.

## Project layout

```
Sources/PickupLabCore/   parsing, device client, sync, storage, analysis (no UI)
Sources/PickupLab/       SwiftUI app: library, explore tools, reports, settings
Tests/                   swift-testing suite with sample captures
scripts/build-app.sh     bundle, sign, notarise
```

## License

MIT. See [LICENSE](LICENSE). The Tonewinder name and logo belong to Tonewinder and are not covered by it.
