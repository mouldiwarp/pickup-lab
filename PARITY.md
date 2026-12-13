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

## App

| Feature | macOS | Windows |
| --- | --- | --- |
| Library (cards, sorting, search) | ✅ | 🟡 needs a check on a real PC |
| Pickup details, construction overrides | ✅ | 🟡 needs a check on a real PC |
| Pickup page: archive / hide menu, Split off a capture | ✅ | 🟡 needs a check on a real PC |
| Library: "Possibly the same pickup" merge, Import files button | ✅ | 🟡 needs a check on a real PC |
| Bulk Edit (column chooser, saved layout) | ✅ | 🟡 needs a check on a real PC |
| Compare (↑ ↓ markers) | ✅ | 🟡 needs a check on a real PC |
| Tone Map (Output default X axis) | ✅ | 🟡 needs a check on a real PC |
| Find Similar | ✅ | 🟡 needs a check on a real PC |
| Sound Target | ✅ | 🟡 needs a check on a real PC |
| Load Simulator | ✅ | 🟡 needs a check on a real PC |
| Neck / Bridge Pairing | ✅ | 🟡 needs a check on a real PC |
| Reports (PDF) | ✅ | 🟡 needs a check on a real PC |
| Sync Log | ✅ | 🟡 needs a check on a real PC |
| Hidden & Archived | ✅ | 🟡 needs a check on a real PC |
| Device Files (delete with verified backup) | ✅ | 🟡 needs a check on a real PC |
| Updates (pending changed captures) | ✅ | 🟡 needs a check on a real PC |
| Sidebar device status, editable address | ✅ | 🟡 needs a check on a real PC |
| Settings (all of AppConfig) | ✅ | 🟡 needs a check on a real PC |
| Settings → Dropdowns editor (values, aliases, archived values) | ✅ | 🟡 needs a check on a real PC |
| Backups and housekeeping | ✅ | 🟡 needs a check on a real PC |
| Auto sync, notifications | ✅ | 🟡 sync, auto sync, full check; in-app toasts, no Windows notifications yet |
| App update check | ✅ | — |
| Chart zoom (drag a band, pinch / wheel) and Shift-drag pan, fitted dB range while zoomed | ✅ | 🟡 needs a check on a real PC |
| Peak labels on response charts (screen and PDF), charts to 20 kHz | ✅ | 🟡 needs a check on a real PC |
| Sync progress (time, checked, new) and Cancel; Settings / address change cancels | ✅ | 🟡 needs a check on a real PC |
| Help window (bundled docs, search) | ✅ | 🟡 needs a check on a real PC |
| Help menu | ✅ | 🟡 needs a check on a real PC |
| ? help buttons on each page | ✅ | 🟡 needs a check on a real PC |
| Launch hooks (`PICKUPLAB_CONFIG`, `_SECTION`, `_OPEN_PICKUP`, `_COMPARE`, `_OPEN_BACKUP`) | ✅ | 🟡 needs a check on a real PC |
