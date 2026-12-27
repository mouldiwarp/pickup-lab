# Data and files

Everything Pickup Lab knows is kept as plain files in one **data folder** (default `~/Documents/Pickup Lab`, or `Documents\Pickup Lab` on Windows, set in **Settings → Storage**). You can back it up, sync it or move it like any other folder.

## Folder layout

```
Pickup Lab/
├── raw/YYYY-MM-DD/NAME.txt          untouched copies of every downloaded capture
├── db/
│   ├── captures.json                 parsed captures (can be rebuilt from raw/)
│   ├── pickups.json                  your pickups: grouping, construction, notes, tags, status
│   ├── sync-log.json                 one entry per sync or device deletion
│   ├── samples.json                  built-in samples you've archived, and Hide sample data (once you change either)
│   └── updates.json                  changed files waiting, ignored versions, last full check
├── batches/YYYY-MM-DD_NAME/          one folder per batch
│   ├── batch.json                    master's values, tolerances, and every measurement
│   └── reference.txt                 a copy of the master's capture
├── incoming/NAME__<sha8>.txt         changed files from the analyser, until accepted
├── config/
│   └── options.json                  dropdown lists and aliases
├── reports/
│   ├── YYYY-MM-DD_HHmm_<title>.pdf   exported reports (never overwritten)
│   ├── labels_….pdf, certificates_….pdf
│   ├── <batch folder>_batch-report.pdf
│   ├── YYYY-MM-DD_HHmm_<batch>/      one PDF for each pickup in a batch
│   └── specs/                        the settings used for each report
└── backups/db-<timestamp>/           snapshots of db/, config/ and batches/
```

Files in `incoming/` are never used when rebuilding from raw; they only reach `raw/` when you accept them.

The raw, reports and backups folders can each be moved elsewhere in Settings → Storage.

All JSON files are written **atomically**: to a temporary file first, then renamed into place, so a crash can't leave a half-written file.

## Raw captures

- Every file downloaded from the analyser is saved **byte for byte** in `raw/<date it was measured>/` under the name it has on the analyser, e.g. `raw/2026-12-20/G_PAF.txt`. Files with no measurement date go in the folder for the day they were downloaded.
- Raw files are never edited or overwritten. A re-measurement with the same name on the same day is saved as `versions/2/G_PAF.txt` in that day's folder, then `versions/3/` and so on; one on another day goes in that day's folder.
- Version 2.0.0 saved such repeats beside the first as `G_PAF (2).txt`. Those files stay where they are, and both kinds are read.
- Libraries started before version 2.0.0 named raw files with a hash, e.g. `G_PAF__3f9a1c2b.txt`. When such a library is opened (or restored from a backup), Pickup Lab renames them the new way, oldest first, and updates the library to match. It takes a backup of the library first, and the file contents are never changed.
- Deleting a pickup from the library keeps its raw files, unless you tick **Also move the raw backup files to the Trash**.

## Captures and pickups

- A **capture** is one measurement file. Its ID is the first 16 characters of its SHA-256 hash, so the same file is never imported twice.
- A **pickup** is the physical pickup. It groups one or more captures (for example a bench capture and an in-guitar capture) and holds everything you add: name, maker, model, serial, guitar, notes, tags, construction details and status (active, hidden or archived).
- Values from the analyser (measurements, Tone DNA, construction fields it filled in) are stored with the capture and are read-only. Your entries are stored with the pickup.
- When you delete a pickup from the library, its capture IDs are remembered in `captures.json` (`deletedIds`), so a later sync or rebuild doesn't bring it back. Importing its raw file by hand removes it from that list.

## Batches

- Each batch is one folder. Its pickups' captures stay in `raw/` like any other; `batch.json` links to them by capture ID, and keeps a copy of their measurements so a result survives if the pickup is deleted.
- Results aren't stored. Pickup Lab works them out from the measurements, the master's values and the tolerances saved in the batch.
- Cleaning up a batch and its results moves its folder to the Trash, after the usual backup.
- There are no customer details in a batch.
- While a batch is being measured, its progress is also kept in `batch-job.json` beside the app's settings file, so it can carry on after a restart. It's removed when the batch ends.

## Capture file format

The analyser writes one `.txt` file per measurement, in two sections.

**`# META`**: one `key,value` per line. Keys Pickup Lab uses:

| Key | Meaning |
| --- | --- |
| `fileName1`, `date`, `hour`, `comments` | Name, date and time of the measurement, comments |
| `RfinalMetadata` | DC resistance (Ω) |
| `ResistanceAt20C` | DC resistance corrected to 20 °C (Ω) |
| `Temperature` | Temperature during the measurement (°C) |
| `InductancefromScan` | Inductance (H) |
| `ParasiticCapacitanceFromScan_pF` | Self capacitance (pF) |
| `SelfResonantFreq`, `SelfResonantPeak_dB` | Unloaded resonant peak and level |
| `LoadedResonantFreq`, `LoadedResonantPeak_dB` | Loaded resonant peak and level |
| `Q_natural_unloaded`, `Q_natural_loaded` | Q of the resonance |
| `SeriesQ`, `LoadedPeakLoss_dB`, `ResonanceFreqForInductance`, `CalculatedLoadedResonantFreq` | Further derived values |
| `TestIntegrity` | Quality flags, separated by `\|` |
| `Brightness`, `Clarity`, `Compression`, `Attack`, `Body` | Tone DNA ratings, 0–100 (often blank) |
| `loadGS`, `polarity`, `magnetType`, `magnetShape`, `pickup_class`, `turns`, `wireAWG`, `insulation`, `wireTension`, `windingMode`, `fillingFactor`, `heightCoil`, `materialCoil` | Construction details entered on the analyser |

Missing values are blank or `nan`.

**`# DATA`**: one row per frequency, about 55 Hz apart up to about 22 kHz:

```
freq_Hz, unloaded_dB, loaded_dB
54.81,   nan,         -0.500
```

In-guitar captures have no unloaded column (all `nan`).

## Backups

- Before every change to the library (sync, edits, merges, hide/archive, delete, import, rebuild, restore) the app copies `db/`, `config/` and `batches/` into `backups/db-<timestamp>/`.
- The newest 20 are kept (**Settings → Storage → Backups to keep**). Raw captures are never removed by this.
- **Settings → Maintenance → Restore…** puts one back. A snapshot of the current state is taken first, so a restore can be undone too. Snapshots from before version 3.1.0 have no batches in them, so restoring one leaves your batches as they are.

## Backup files

**Export backup** writes `PickupLab-Backup-YYYY-MM-DD_HHMM.zip` containing:

```
manifest.json      format, app version, date, counts
db/                captures.json, pickups.json, sync-log.json, updates.json
config/            options.json, logo, background
batches/           your batches
reports/specs/     records of reports you've made
raw/YYYY-MM-DD/    every raw capture file
```

**Import backup** merges by ID: captures by their checksum-based ID, pickups by pickup ID. Batches go by folder name, and the copy with more measurements is kept. It never removes anything from the library, and takes a snapshot first. See [Backup files](user-guide.md#backup-files).

## Rebuilding

**Settings → Maintenance → Rebuild library from raw files…** re-reads every raw file and rebuilds `captures.json`. Use it after updating the app if the parser has improved. Your pickups, construction details, notes and status are kept, and deleted pickups stay deleted.

## App settings

App settings (device address, folders, report branding and so on) are stored separately, in `~/Library/Application Support/PickupLab/config.json` (`%APPDATA%\PickupLab\config.json` on Windows). Set the environment variable `PICKUPLAB_CONFIG` to use a different file (see [Settings](settings.md#using-a-different-settings-file)).
