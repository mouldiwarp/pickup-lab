# CLAUDE.md

Pickup Lab is a native app for macOS (SwiftPM, Swift 6.2, macOS 15+, no Xcode project) and Windows 10/11 (C#, in
`windows/`), for people who measure guitar pickups with a **Tonefinder** analyser: it syncs captures off the device over HTTP, keeps untouched backups, and
gives a library, comparisons, modelling tools and PDF reports. User docs are in `docs/` (start at `docs/README.md`);
`docs/building.md` covers building, signing and releasing.

## First: who are you working for?

If `gh api user -q .login` (or the Git identity) isn't **mouldiwarp**, you're helping a contributor. Read
[COLLABORATORS.md](COLLABORATORS.md) now and follow it where the two differ: the release, preview, signing and
"user's copy" notes below are for the owner's Mac. Do the Git and GitHub work for them, explaining each step in a plain
sentence, because they may be new to it. The project's skills cover the usual jobs: `start-change`, `try-windows-app`,
`share-change` and `import-tonefinder-source`.

## Who uses it (why changes are careful)

- **It's public and shared.** The Tonefinder's makers link to it from their website. This repo is the only home of
  both the Mac and Windows apps. Keep behaviour stable, keep the docs and changelog current with every user-visible
  change, and don't add anything specific to the owner's own library or network.
- **Pickup Designer** (a private companion app) is a separate companion app that reads this app's
  library through `PickupLabCore`, pinned to an exact release tag. It was made separate on purpose so experimental
  modelling never touches this app. A change to the storage format (`Store`, `Models`, `Options`) needs a release
  here and then a pin bump there. Fields Pickup Designer needs but an older pinned core doesn't list (e.g.
  `coreLength` / `coreWidth`) it reads straight from `Pickup.construction`.

## Windows app (`windows/`)

A Windows 10/11 version (C#/.NET 10, WPF) lives in `windows/` and is kept at feature parity with this app. It is a
native port, not shared code. `PARITY.md` tracks each feature on both platforms.
- **Every user-visible change goes into both apps in the same PR**, or its PARITY.md row is marked pending and the
  changelog says "(Mac only for now)".
- `shared/golden/*.json` pins shared behaviour (parsing, Tone DNA, similarity, pairing, load model, search, formatting).
  Swift writes them: `PICKUPLAB_WRITE_GOLDEN=1 swift test --filter GoldenTests`. Both test suites check them.
  `shared/library-sample/` is a data folder written by this app, used for the Windows format round-trip tests.
- **Help and tooltips:** the in-app help is generated from `docs/` and tooltip text from
  `shared/help-source/tooltips/*.json` by `dotnet run --project tools/HelpGen` (CI runs it with `--check`). After a
  docs or tooltip change, run it and commit the output. New controls whose purpose isn't obvious get a tooltip from
  `Tips` in both apps, never a literal string.
- The data folder format is the contract: Windows reads and writes the same JSON, so libraries and backups move between them.
- `Package.swift` stays at the repo root because Pickup Designer pins `PickupLabCore` from here by tag.
- `windows/src/PickupLab.Core` targets plain `net10.0`, so `dotnet test windows/PickupLab.slnx` runs on macOS as well.
  The WPF app needs Windows to run; CI builds it, and final checks happen on a real PC.

## Commands

```bash
swift build -c release && swift test
dotnet test windows/PickupLab.slnx          # Windows core tests (golden files), runs on macOS too
scripts/build-app.sh                       # dist/Pickup Lab.app + dist/PickupLab-<ver>.zip, signed and notarized
                                           # (scripts/local.env holds the signing settings; it rebuilds dist/,
                                           #  so quit the user's copy first)
```

**Tonefinder software:** `shared/firmware.json` names the device firmware this version needs (`Firmware.swift` / `Firmware.cs`
hold the same values). Any change that needs newer firmware must publish that file and be tested on a real Tonefinder before
release: `scripts/check-firmware.sh [--release]`, see docs/building.md. Never set `testedOnDevice` unless the user says they tested it.

Release (only when the user asks): changelog heading `## x.y.z` → `VERSION=x.y.z scripts/build-app.sh` →
`cp dist/PickupLab-x.y.z.zip dist/PickupLab.zip` → `git tag vx.y.z && git push origin vx.y.z` →
`gh release create vx.y.z dist/PickupLab-x.y.z.zip dist/PickupLab.zip --title "Pickup Lab x.y.z" --notes-file <notes>`.
The `PickupLab.zip` copy keeps `releases/latest/download/PickupLab.zip` (the website's Download button) working.
Pushing the tag also starts `.github/workflows/release.yml`, which adds `PickupLab-Windows-{x64,arm64}-x.y.z.zip`
plus unversioned copies (the website's Windows links) to that release once it exists (it waits up to an hour). Keep `<Version>` in
`windows/Directory.Build.props` in step with the release.
Unreleased work goes under `## Unreleased` in CHANGELOG.md.
Preview builds for partners (only when the user asks): `scripts/preview.sh x.y.z` publishes a GitHub pre-release
`vx.y.z-preview.N` from the current commit (Mac zip from `dist/preview/`, Windows zips added by release.yml). It never
changes `releases/latest`. See docs/building.md.

## Running it during development

- The user runs `dist/Pickup Lab.app` with their real library. Never kill it;
  quit it with `osascript -e 'tell application id "io.github.pickuplab.PickupLab" to quit'` and wait before
  rebuilding. Launch your own copy and kill only its PID; screenshot it by PID (window capture), not by title.
- **Never write to the user's library while testing.** Point a copy at a scratch library with
  `PICKUPLAB_CONFIG=<config.json>` (its `dataRoot` a scratch folder). Other launch hooks (environment variables,
  AppModel.swift): `PICKUPLAB_SECTION=<Section rawValue>`, `PICKUPLAB_OPEN_PICKUP=<id>`, `PICKUPLAB_COMPARE=<ids>`, `PICKUPLAB_REPORT=<ids>`,
  `PICKUPLAB_OPEN_BACKUP=<file>`, `PICKUPLAB_OPEN_BATCH=<batch folder name>`, `PICKUPLAB_REPORT_BATCH=<batch folder name>`,
  `PICKUPLAB_LABELS_BATCH=<batch folder name>`, `PICKUPLAB_POLL=<seconds between looks for a measurement>`.
- The bare `.build/release/PickupLab` binary uses the "PickupLab" defaults domain, separate from the bundled app's.
- Public screenshots (README, website) must not show the owner's paths or anything else personal.
- Don't poke the device beyond read-only GETs without asking; it's the user's analyser. That includes starting a
  measurement: test Direct Control and Batch Measurement with `python3 tools/demo/fakedevice.py <captures> <port> --direct`.

## Decisions worth remembering

- **Made with Tonewinder.** Pickup Lab is made in collaboration with Tonewinder (tonewinder.es), who make the Tonefinder and
  gave us their logo to show. It's in the sidebar and the About window; the agreed wording is in `Partner`
  (`AboutWindow.swift`, `Services/Partner.cs`). Never go back to "independent" or "not affiliated".
- **Device values are never changed.** User edits are overrides in `Pickup.construction`; clearing one goes back to
  the analyser's value. Raw capture files and backups stay untouched.
- **The app may start measurements** with Tonefinder's three Direct Control commands (`DirectControl.swift`), and only when
  the user presses the button. A start is sent once and never repeated: a lost answer is resolved by asking for the status.
  Reset and clock stay blocked, and `DeviceClient`'s own allow-list is unchanged. Tonefinder is happy
  for these commands to be public.
- **Tonefinder software is checked first** on every connection. Direct Control and Batch Measurement are locked until the
  device has reported a new enough version (`FirmwareState.isCurrent`); not knowing yet also counts as locked.
- **The app may install Tonefinder software** (`FirmwareUpdate.swift` / `.cs`; the owner and Tonewinder agreed, 2026-12-29), only when the
  user presses Update device and confirms. It sends only the file whose size and SHA-256 are built in, only over software
  whose update code has been read (`updatesFrom`), once, never by itself. Read notes/tonefinder-update.md before changing
  it. Never upload to the real Tonefinder yourself; test with `fakedevice.py --update=…`.
- **Batches belong to Device → Batch Measurement**, not the Library, which leaves batch pickups out unless asked. Reports
  and Labels are under **Paperwork**: documents made from pickups, apart from working with them.
- **Tone DNA of all 100s is "not rated"**, not real data (`Parser.swift`): such captures show Pickup Lab's estimate
  and don't calibrate it.
- **Output on the Tone Map** is √(inductance) as a percentage of the library median (voltage follows turns, L follows
  turns²). It ignores magnet strength and metal parts; the docs say so. It's the default X axis.
- **Compare table** marks highest / lowest with ↑ ↓, not colour: gold and teal are the pickups' own colours.
- **Device address** can be edited from the sidebar status panel as well as Settings, because home routers hand the
  Tonefinder new DHCP addresses and auto-detection doesn't find it.
- **Bulk Edit columns** use `TableColumnCustomization`, saved as JSON in `@AppStorage("bulkEditColumns")`.
  The app module's own `enum Section` shadows SwiftUI's: write `SwiftUI.Section` in views.
- **Performance:** switching sections was slow; Bulk Edit uses native pop-ups that only rebuild when their choices
  change (`FastPopUp.swift`). Keep heavy work out of view bodies.
- **Core length / Core width** (free fields, no device key) exist for Pickup Designer's turn-length model.

## Git

Public repo: commits use the mouldiwarp noreply identity (the global pre-commit hook enforces it). Commit, push,
tag or release only when asked.
