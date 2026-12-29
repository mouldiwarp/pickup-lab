# Building from source

## Requirements

- macOS 15 or later
- Xcode 26 (Swift 6.2)

## Build, test and run

```sh
git clone https://github.com/mouldiwarp/pickup-lab.git
cd pickup-lab
swift build            # debug build
swift test             # unit tests, no analyser needed
swift run PickupLab    # run without bundling (no app icon or notifications)
```

To build a proper app bundle:

```sh
NOTARIZE=0 scripts/build-app.sh
open "dist/Pickup Lab.app"
```

`build-app.sh` builds a universal (Apple Silicon + Intel) release, assembles `dist/Pickup Lab.app` with its icon and `Info.plist`, signs it, and zips it as `dist/PickupLab-<version>.zip`.

| Variable | Default | Meaning |
| --- | --- | --- |
| `VERSION` | latest git tag, else 0.1.0 | `CFBundleShortVersionString` and zip name |
| `BUILD_NUMBER` | number of commits | `CFBundleVersion` |
| `BUNDLE_ID` | `io.github.pickuplab.PickupLab` | Bundle identifier |
| `ICON` | `Resources/AppIcon.png` | 1024 px PNG for the app icon |
| `SIGN_IDENTITY` | `-` (ad-hoc) | Certificate name or SHA-1 |
| `NOTARY_PROFILE` | | notarytool keychain profile |
| `NOTARY_KEY_PATH`, `NOTARY_KEY_ID`, `NOTARY_ISSUER_ID` | | App Store Connect API key, as an alternative to a profile |
| `NOTARIZE` | 1 | Set to 0 to skip notarisation |

## Signing and notarisation

To share the app with other Macs you need an Apple Developer account and a **Developer ID Application** certificate.

Put your settings in `scripts/local.env`. It's git-ignored, so your name and IDs stay out of the repo, and `build-app.sh` reads it automatically:

```sh
SIGN_IDENTITY=<certificate name or SHA-1 from `security find-identity -v -p codesigning`>

# either a notarytool keychain profile…
NOTARY_PROFILE=pickuplab
# …or an App Store Connect API key
NOTARY_KEY_PATH=~/path/AuthKey_XXXXXXXXXX.p8
NOTARY_KEY_ID=XXXXXXXXXX
NOTARY_ISSUER_ID=<issuer UUID>
```

To create a keychain profile once:

```sh
xcrun notarytool store-credentials pickuplab --apple-id <apple-id> --team-id <TEAMID>
```

With a signing identity set, the app is signed with the hardened runtime and a secure timestamp. With notary credentials too, it's submitted to Apple, and the ticket is stapled to the app before zipping. A stable signature also means macOS remembers the Documents and Local Network permissions between builds.

The app isn't sandboxed, so it can use data folders anywhere. A Mac App Store build would need App Sandbox with `network.client` and `files.user-selected.read-write`, and security-scoped bookmarks for custom folders.

## Tonefinder software

Some features need a certain version of the Tonefinder's own software (firmware). `shared/firmware.json` says which one this
version of Pickup Lab needs, where users download it, and when it was tried on a real Tonefinder.

```sh
scripts/check-firmware.sh              # downloads it from the public link and checks it; leaves it in firmware/ to install
scripts/check-firmware.sh --release    # the same, and fails unless it has been tried on a real Tonefinder
```

`preview.sh` runs the first, and `build-app.sh` with a release `VERSION` runs the second. The release workflow runs them again
before it adds the Windows zips. When a change needs newer Tonefinder software:

1. Publish the file as a GitHub pre-release of its own, so it never becomes the latest release:
   `gh release create tonefinder-x.y.z <file> --prerelease --latest=false --title "Tonefinder software x.y.z" --notes-file <notes>`
2. Update `shared/firmware.json` and the constants in `Firmware.swift` and `Firmware.cs`: name, version, link, size and SHA-256, and
   `updatesFrom`, the versions Pickup Lab may install it over (see `notes/tonefinder-update.md`). Check that the note about the
   TFT version (`touchscreenNote`) still holds. The tests compare them.
   Clear `testedOnDevice`.
3. Run `scripts/check-firmware.sh`, install the software on a Tonefinder with **Update device**, and test Direct Control and Batch
   Measurement with it. Then put the date in `testedOnDevice`.
4. Update the version in the docs. To try the update message without a Tonefinder, run `tools/demo/fakedevice.py` with
   `--direct --firmware=none`. **Update device** works with it too; `--update=refuse|cut|lost|old|gone` tries what can go wrong.

**Names are Tonewinder's.** The Tonefinder reports three at `/pickupLab/control`: `firmware` (TF_43, the software), `version` (3.0.2,
the Direct Control release, the one compared) and `build` (both together). Always show users the first two, as
"TF_43 (Direct Control 3.0.2)", never 3.0.2 alone.

Keep the older `tonefinder-*` pre-releases: earlier versions of Pickup Lab link to them.

## Publishing a release

```sh
VERSION=0.1.1 scripts/build-app.sh
cp dist/PickupLab-0.1.1.zip dist/PickupLab.zip
git tag v0.1.1 && git push origin v0.1.1
gh release create v0.1.1 dist/PickupLab-0.1.1.zip dist/PickupLab.zip --title "Pickup Lab 0.1.1" --notes-file notes.md
```

Attaching a copy named `PickupLab.zip` keeps the link `releases/latest/download/PickupLab.zip` working for every release.

## Preview builds

To let people try work before it's released, publish a preview from any branch:

```sh
scripts/preview.sh 0.3.2              # v0.3.2-preview.1, then .2, .3 … each time
DRY_RUN=1 scripts/preview.sh 0.3.2    # build the Mac zip only, to check it first
```

The argument is the version the preview leads up to. The script builds the Mac app as `0.3.2-preview.N` into
`dist/preview/` (signed and notarised as `scripts/local.env` says), tags the commit, pushes the tag and creates a
GitHub **pre-release** with the Mac zip. The release workflow then adds the two Windows zips to it, about 10 minutes
later. The notes are the changelog's `## Unreleased` section, under a short warning that it's a preview.

A pre-release is never the latest release, so the website's Download button keeps giving the last real one. Both apps
show the preview's version (for example `Version 0.3.2-preview.1`) in the sidebar, so testers can say which build they
mean. Share the link the script prints. Remove an old preview with `gh release delete v0.3.2-preview.1 --cleanup-tag`.

## App icon

The icon is drawn in code:

```sh
swift scripts/make-icon.swift                  # writes Resources/AppIcon.png (1024 px)
swift scripts/make-icon.swift preview.png 256  # any size, for previews
scripts/make-windows-icon.sh                   # the Windows app's PickupLab.ico and sidebar logo
```

## Live tests

Tests against a real analyser or data folder are skipped unless you set these variables. They only read.

```sh
PICKUPLAB_LIVE_HOST=192.168.1.50 PICKUPLAB_LIVE_DATA="~/Documents/Pickup Lab" swift test --filter Live
```

## Project layout

```
Sources/PickupLabCore/        no UI; covered by the tests
  Parser.swift                capture .txt parser, in-guitar rule
  DeviceClient.swift          allow-listed HTTP/1.0 client for the analyser
  Store.swift                 sync, data folder, backups, edits, deletes
  Models.swift                captures, pickups, reports, construction fields
  Library.swift               search queries, similarity, pairing
  Analysis.swift              Tone DNA estimates, load and treble-bleed model
  Options.swift               dropdown lists and aliases
  AppConfig.swift             app settings
Sources/PickupLab/            SwiftUI app
  PickupLabApp.swift          window, sidebar, sync scheduling
  Views/                      library, pickup detail, bulk edit, explore, device files, settings
  Charts/                     frequency response, radar and load charts
  Report/                     report form and PDF rendering
Tests/PickupLabCoreTests/     swift-testing suite, with sample captures in Fixtures/ and GoldenTests
shared/golden/                expected results written by Swift, checked by both test suites
shared/library-sample/        a small data folder for the Windows format round-trip tests
windows/                      the Windows app (see below)
Resources/                    app icon (AppIcon.png), Tonewinder's logo and entitlements
scripts/                      build-app.sh, make-icon.swift
docs/                         user documentation
```

## Windows app

The Windows 10/11 app is a native C#/.NET 10 port in `windows/`, kept at feature parity with the Mac app
([PARITY.md](../PARITY.md)). It shares no code with the Swift app. Instead, both read the same data folder format, and
the golden files in `shared/golden/` pin shared behaviour such as parsing, Tone DNA, similarity, pairing, the load model,
search and formatting.

```
windows/src/PickupLab.Core/   net10.0 class library: the port of PickupLabCore (builds and tests on macOS too)
windows/src/PickupLab.App/    WPF app (net10.0-windows)
windows/src/PickupLab.Reports/ PDF reports (SkiaSharp), net10.0 so its tests run on macOS
windows/tests/                xUnit tests against shared/golden and shared/library-sample
windows/build/                build-windows.ps1: self-contained win-x64 and win-arm64 zips
```

```bash
dotnet test windows/PickupLab.slnx                               # on macOS or Windows
PICKUPLAB_WRITE_GOLDEN=1 swift test --filter GoldenTests         # after changing shared behaviour in Swift
```

Releases: pushing a `vX.Y.Z` tag starts `.github/workflows/release.yml`. It builds `PickupLab-Windows-x64-X.Y.Z.zip` and
`PickupLab-Windows-arm64-X.Y.Z.zip` with `windows/build/build-windows.ps1`, waits up to an hour for the release to be
created (by hand, with the Mac zips), then uploads them to it, with copies named `PickupLab-Windows-x64.zip` and
`PickupLab-Windows-arm64.zip` for the website's `releases/latest/download` links. Preview tags get the versioned zips only. If the release is made later than that, re-run
the job. To build the zips on a PC: `./windows/build/build-windows.ps1 -Version x.y.z`.

The WPF app builds on macOS, but it only runs on Windows. CI builds and tests it on a Windows runner. A change to
shared behaviour has to be made in both apps, or CI fails on the golden files.

## Help and tooltips

The in-app help is built from these docs. `tools/HelpGen` turns `docs/*.md` and `CHANGELOG.md` into a small help
site in `shared/help/`, with contents, search and light and dark styling. Both apps show those pages: the Mac app
bundles them in `Contents/Resources/Help`, and the Windows app ships them in a `Help` folder next to `PickupLab.exe`.
The pages, their order and the topics the apps open (the ? button on each page) are listed in
`shared/help-source/topics.json`.

Tooltip text is shared word for word between the apps. Each area of the app has a file in
`shared/help-source/tooltips/` (for example `"library.searchField": "…"`). HelpGen turns them into a `Tips` constant
for each app: `Sources/PickupLab/Generated/Help.swift` (`.help(Tips.librarySearchField)`) and
`windows/src/PickupLab.App/Generated/Help.cs` (`ToolTip="{x:Static app:Tips.LibrarySearchField}"`). A tooltip that is
used but not defined is a build error on both platforms.

After editing a doc or a tooltip, run:

```bash
dotnet run --project tools/HelpGen          # regenerate shared/help and the Tips files
dotnet run --project tools/HelpGen -- --check   # what CI runs: fails if anything is out of date
```

Don't edit the generated files by hand. HelpGen also fails if a help link or topic points at a heading that
doesn't exist, so renaming a heading in the docs may mean updating `topics.json`.

## Device safety for contributors

The analyser has pages that reset it, upgrade its firmware and change its clock. `DeviceClient` only allows `GET /serverFiles`, `GET /<name>.txt` and `POST /delete`, and refuses anything else. `DirectControl` (`DirectControlClient` on Windows) is separate and sends only Tonefinder's three Direct Control commands: status, start and acknowledge. Please keep both that way: tests check them.

The rules for Direct Control: a start is sent only when the user asks, exactly once, after the job has been saved; a lost answer is resolved by asking for the status, never by starting again; and a result is acknowledged only once it's in the library.

To try these pages without an analyser, run `python3 tools/demo/fakedevice.py <folder of captures> <port> --direct` and set the address to `127.0.0.1` with that port. `PICKUPLAB_POLL=1` makes the app look every second instead of every five.

## Contributing

Issues and pull requests are welcome. Please run `swift test` (and `dotnet test windows/PickupLab.slnx` if you changed shared behaviour or the Windows app) before opening a pull request, and don't commit real customer captures, device addresses or signing details.
