# Feature parity: macOS and Windows

Pickup Lab has two native apps in this repo: the macOS app (Swift, `Sources/`) and the Windows 10/11 app
(C#/.NET, `windows/`). They read and write the same data folder format, so a library or backup moves freely between them.

**Rule:** every user-visible change lands in both apps in the same pull request. If one side can't be done there,
mark its row **pending** below and say "(Mac only for now)" or "(Windows only for now)" in the changelog entry.

Shared behaviour is pinned by `shared/golden/*.json`. The Swift tests write and check these files
(`PICKUPLAB_WRITE_GOLDEN=1 swift test --filter GoldenTests`), and the C# tests read the same files, so a change to parsing,
Tone DNA, similarity, pairing, the load model, search or formatting has to be ported, or CI fails.

Status: ✅ done · 🟡 partial · ⏳ pending · — not started

## Core (no UI)

| Area | Swift | Windows | Golden / test |
| --- | --- | --- | --- |
| Capture parser, listing parser | ✅ | ✅ | parser.json, listing.json |
| Options, aliases, construction resolve, grouping | ✅ | ✅ | options.json |
| Data folder JSON format (db/, config/) | ✅ | ✅ | library-sample round trip |
| Store: atomic writes, snapshots, backups to keep | ✅ | ✅ | StoreTests, library-sample import |
| Device client (read-only GETs, guarded delete, finish at Content-Length) | ✅ | ✅ | loopback wire tests, CompleteLength |
| Chart maths: zoom, band select, pan, peak, fitted range, label spacing | ✅ | ✅ | chart.json |
| Sync: incremental, full check, pending updates, progress, cancel | ✅ | ✅ | SyncTests (fake device) |
| Tone DNA model (fitted / heuristic, "not rated" all-100s) | ✅ | ✅ | analysis.json |
| Similarity, pairing, load model, treble bleed | ✅ | ✅ | analysis.json |
| Library views, search query, formatting | ✅ | ✅ | analysis.json, format.json |
| Backup archive (zip export / open / restore) | ✅ | ✅ | cross-platform zip |
| Raw file names (raw/<day measured>/NAME.txt; old NAME__<sha8>.txt still read) | ✅ | ✅ | RawFileNameTests, library-sample |
| Repeats saved as raw/<day>/versions/N/NAME.txt, numbered with any old "NAME (N).txt" | ✅ | ✅ | RawFileNameTests |
| Rebuild from raw keeps repeats in order; no backup when a sync adds nothing; tidy skips real names ending __<8 hex> | ✅ | ✅ | RawFileNameTests |
| Batches: batches/<date>_<name>/batch.json, results, search, snapshots and backup files (more measurements wins) | ✅ | ✅ | batch.json, BatchTests |
| Direct Control protocol, batch plan, names and running job; 3.0.x batches copied in once | ✅ | ✅ | batch.json, BatchTests, MeasuringTests |
| Label sheets, serial numbers and QR code text | ✅ | ✅ | labels.json, MeasuringTests |
| Radar maths with a start angle and axis name positions | ✅ | ✅ | radar-axes.json |
| Built-in sample library (shared/sample-library, merged in memory, archive state in db/samples.json) | ✅ | ✅ | samples.json, BuiltInSampleTests |

## App

| Feature | macOS | Windows |
| --- | --- | --- |
| Library (cards, sorting, search) | ✅ | ✅ |
| Pickup details, construction overrides | ✅ | ✅ |
| Pickup page: archive / hide menu, Split off a capture | ✅ | ✅ |
| Sample pickups: SAMPLE badge, read-only page, archive / restore only, samples hint, not in Bulk Edit or Hidden count | ✅ | ✅ checked in the Windows test VM |
| Hide sample data (Library page checkbox, `hidden` in db/samples.json) | ✅ | ✅ checked in the Windows test VM |
| Device text placeholders ("n.a.", "Pending", "by hand" in a numeric field) read as not set; integrity flags only in capitals | ✅ | ✅ |
| Pickup page: Re-sync from Analyser (confirm lists edited values; backup first) | ✅ | ✅ built, to check on a PC |
| Pickup page: "Other versions are in …" Merge into this pickup | ✅ | ✅ built, to check on a PC |
| Pickup page order: chart, measurements, then compact collapsible Tone DNA (remembered) | ✅ | ✅ built, to check on a PC |
| Pickup chart: 100 Hz – 20 kHz, dB range menu (−15 to +25 dB / Fit library), reports follow it | ✅ | ✅ built, to check on a PC |
| Library: "Possibly the same pickup" merge, Import files button | ✅ | ✅ |
| Bulk Edit (column chooser, saved layout) | ✅ | ✅ |
| Bulk Edit: hide / archive / restore selected rows (Move… menu, right-click) | ✅ | ✅ build only, not yet checked on a PC |
| Compare (↑ ↓ markers) | ✅ | ✅ |
| Quality Control (reference vs pickup, the Tonefinder's nine parameters and tolerances, PASS / FAIL) | ✅ | ✅ built, to check on a PC |
| Tone Map (Output default X axis) | ✅ | ✅ |
| Find Similar (detail pane, highlighted ring) | ✅ | ✅ built, to check on a PC |
| Sound Target (draggable radar, overlay, Reset) | ✅ | ✅ built, to check on a PC |
| Load Simulator | ✅ | ✅ |
| Pickup Pairing (neck / bridge) | ✅ | ✅ |
| Pickup Pairing: three-pickup neck / middle / bridge sets (Two / Three pickups switch) | ✅ | ✅ checked in the Windows test VM |
| Reports (PDF) | ✅ | ✅ |
| Reports: up to 10 pickups; Comparison page loaded / unloaded curves, key figures on a second page above 4 pickups in blocks of 5, no peak labels above 5, names wrap to two lines | ✅ | ✅ checked in the Windows test VM |
| Report pickup page: chart first, small Tone DNA radar (optional), Quality Control pages, logo hint | ✅ | ✅ checked in the Windows test VM |
| Tone DNA radars laid out as on the Tonefinder, small ones labelled, values on hover in the Library (app and PDF) | ✅ | ✅ checked in the Windows test VM |
| Sidebar groups: Pickups, Explore, Paperwork (Reports, Labels), Device (Direct Control, Batch Measurement, Updates, Device Files, Sync Log) | ✅ | ✅ checked in the Windows test VM |
| Tonefinder software check: asked first on every connection; Direct Control and Batch Measurement greyed out until it's TF_43 (Direct Control 3.0.2) or later; version shown in the connection box; update message with download and steps | ✅ | ✅ checked in the Windows test VM |
| Update device: downloads the Tonefinder software, checks it against the built-in checksum, installs it and waits for the restart | ✅ worked on one real Tonefinder; Tonewinder's check to come | ✅ checked in the Windows test VM, not yet on a real Tonefinder |
| Direct Control: check, start a pickup or guitar measurement, fetch the result; one start per press, lost answers resolved by status | ✅ | ✅ checked in the Windows test VM |
| Batch Measurement: setup with reference, tolerances, names and details; measure, retest, space bar; carries on after the app was closed; previous batches | ✅ | ✅ checked in the Windows test VM |
| Syncing, device deletes and address changes wait while a measurement runs; a warning before closing the app | ✅ | ✅ checked in the Windows test VM |
| Batch summary page, batch link on the pickup page, "Include batch pickups" in the Library and on the Explore pages | ✅ | ✅ checked in the Windows test VM |
| Batch summary: chart of how the readings are spread | ✅ | ✅ checked in the Windows test VM |
| A sound when a measurement ends: pass, fail, done, no result; on or off in Settings | ✅ | ✅ not yet heard on a Windows PC |
| Clean up batches: device files, pickups, results; one batch or several | ✅ | ✅ checked in the Windows test VM |
| One PDF report for a whole batch | ✅ | ✅ checked in the Windows test VM |
| Labels on Avery sheets and certificates with QR codes; serial numbers saved on export (Windows keeps the position adjustment behind a button) | ✅ | ✅ checked in the Windows test VM |
| Reports: one PDF for each pickup in a batch, in a folder of its own | ✅ | ✅ checked in the Windows test VM |
| Pickup chooser: search, groups for own pickups / each batch / samples, tick several in Reports, Compare and Load Simulator | ✅ | ✅ checked in the Windows test VM |
| Sync Log | ✅ | ✅ |
| Hidden & Archived | ✅ | ✅ |
| Device Files (delete with verified backup) | ✅ | ✅ |
| Updates (pending changed captures) | ✅ | ✅ |
| Sidebar device status, editable address | ✅ | ✅ |
| Version next to the app name at the top of the sidebar; versioned download zips | ✅ | ✅ checked in the Windows test VM |
| Settings (all of AppConfig) | ✅ | ✅ |
| Settings → Dropdowns editor (values, aliases, archived values) | ✅ | ✅ |
| Backups and housekeeping | ✅ | ✅ |
| Auto sync, notifications | ✅ | 🟡 sync, auto sync, full check; in-app toasts, no Windows notifications yet |
| App update check | ✅ | — |
| Chart zoom (drag a band, pinch / wheel) and Shift-drag pan, fitted dB range while zoomed | ✅ | ✅ |
| Chart navigation extras (differ on purpose): Mac ⌘-scroll zoom, sideways swipe and middle-drag move along; Windows middle-drag moves in any direction (up/down fixes the dB range until reset) | ✅ | ✅ built, to check on a PC |
| Sidebar Library (and Mac Go → Library) always returns to the library from an open pickup | ✅ | ✅ built, to check on a PC |
| Peak labels on response charts (screen and PDF), charts to 20 kHz | ✅ | ✅ |
| Sync progress (time, checked, new) and Cancel; Settings / address change cancels | ✅ | ✅ |
| Help window (bundled docs, search) | ✅ | ✅ |
| Help menu | ✅ | ✅ |
| Tonewinder logo in the sidebar; About window (Mac: app menu, Windows: ? menu) | ✅ | ✅ checked in the Windows test VM |
| ? help buttons on each page | ✅ | ✅ |
| Launch hooks (`PICKUPLAB_CONFIG`, `_SECTION`, `_OPEN_PICKUP`, `_COMPARE`, `_OPEN_BACKUP`, `_OPEN_BATCH`, `_REPORT_BATCH`, `_LABELS_BATCH`, `_POLL`) | ✅ | ✅ |
