# Settings reference

Open **Settings** with ⌘, (or **Pickup Lab → Settings…**). On Windows, press Ctrl+, or the gear at the bottom of the sidebar. Changes apply when you press **Apply**; **Revert** throws them away.

App settings are stored in `~/Library/Application Support/PickupLab/config.json` (`%APPDATA%\PickupLab\config.json` on Windows). Everything else lives in the data folder (see [Data and files](data-and-files.md)).

## Storage

| Setting | Default | Notes |
| --- | --- | --- |
| Data folder | `~/Documents/Pickup Lab` | Holds the database, raw backups, reports and backups. |
| Raw captures folder | inside the data folder | Optional. Use it to keep raw files somewhere else, for example on a backed-up drive. |
| Reports folder | inside the data folder | Optional. |
| Backups folder | inside the data folder | Optional. |
| Backups to keep | 20 | Older snapshots are deleted automatically. |

**Show data folder**, **Show raw captures**, **Show reports** and **Show backups folder** open them in Finder (File Explorer on Windows).

## Device

| Setting | Default | Notes |
| --- | --- | --- |
| Address | (empty) | The analyser's IP address or host name, e.g. `192.168.1.50` or `tonefinder.local` |
| Port | 80 | |
| Test connection | | Lists the device's files without downloading anything, and shows how many there are |
| List timeout | 5 s | How long to wait for the file list. A device that's off is reported quietly. |
| Download timeout | 15 s | Per file |
| Retries per file | 1 | |
| Pause between downloads | 0 ms | Increase if the analyser struggles with back-to-back downloads |
| Check for new files | Every 10 min | **Off** disables automatic checks. Checks only run while the app is open. |
| Sync when the app opens | On | |
| Notify when new captures arrive | On | A notification listing the new captures, and one when a changed file is waiting. On Windows it appears inside the app. |
| Play a sound when a measurement ends | On | For Direct Control and Batch Measurement. The [user guide](user-guide.md#batch-measurement) lists the sounds. |
| Full check | Every day | Downloads every file and compares checksums, to catch edits that kept the same size. 6, 12, 24 or 48 hours, weekly, or **Off**. **Full check now** runs one straight away. |
| Ask before applying changed files | On | Holds changed copies of captures you already have on the Updates page until you accept them. Off adds them straight away as new versions. |
| macOS permission | | Mac only. Shows whether Local Network access is allowed. **Check / ask macOS** asks for it; **Open System Settings** opens the right page if it was denied. |

## Captures

| Setting | Default | Notes |
| --- | --- | --- |
| Name prefixes | `G_, G-` | Captures whose file name starts with one of these are in-guitar captures. Case is ignored. |
| Also use the device's GUITAR TEST flag | On | Treat captures the analyser marks as guitar tests as in-guitar too |
| Re-apply rule to existing captures | | Updates the library after you change the rule |

## Reports

| Setting | Default | Notes |
| --- | --- | --- |
| Company name | (empty) | Shown on the cover and in the footer |
| Logo | (none) | PNG, JPEG or PDF. Shown on the cover. |
| Footer text | Individually measured pickups | |
| Sign-off line | (empty) | e.g. "Measured and voiced by …" |
| Paper | A4 | Or US Letter |
| Open the PDF after export | On | |

### Window background

| Setting | Default | Notes |
| --- | --- | --- |
| Show background | On | |
| Photo | (none) | Optional PNG or JPEG shown behind the main area. Without one, a plain dark background is used. |
| Photo strength | 30% | |

Branding and background images are read from your own computer when the app runs. They are never built into the app.

## Load model

The standard guitar circuit used by the Load Simulator's **Reset to defaults from Settings** button and the report's "In a typical guitar" page.

| Setting | Default |
| --- | --- |
| Cable capacitance | 470 pF |
| Volume pot | 500 kΩ |
| Tone pot | 500 kΩ |
| Tone capacitor | 0.022 µF (22 nF), up to 0.47 µF |
| Amp input impedance | 1000 kΩ |

**Restore standard values** puts these back. See [Load Simulator](load-simulator.md).

## Dropdowns

The lists behind the construction fields: pickup type, position, magnet type and shape, wire gauge, insulation, winding mode, coil material, cover, baseplate and potting. (Polarity and guitar model are still stored but no longer shown, so their lists are hidden.)

- **Add** a value, edit its **label**, drag rows to reorder. On Windows, drag the grip at the start of a row, or use Alt+Up / Alt+Down.
- **Archive** a value to hide it from new choices. Values are never deleted, so older pickups keep their details.
- **Aliases** (comma separated) map the analyser's spellings to your value. For example, `ALNICO 2, A2` can map to *Alnico 2*.
  Spellings the app knows itself, such as `ENAMEL` for *Plain enamel*, are recognised even if your lists were made before
  the app learned them, as long as the item is still in your list. Your own aliases take priority.
- **Device values not in this list** shows spellings the analyser used that don't match anything yet. Click **+ value** to add one.
- Press **Save lists** to keep your changes. They are stored in `config/options.json` in the data folder.

## Maintenance

| Action | What it does |
| --- | --- |
| Import capture files… | Adds `.txt` files from disk, for example captures copied off the analyser another way, or a raw backup of a deleted pickup |
| Rebuild library from raw files… | Re-reads every raw backup and rebuilds the captures database. Your pickups, construction details and notes are kept. Deleted pickups stay deleted. |
| Export backup… | Saves a date-and-time-stamped `.zip` of the database, lists, logo, background, report records and every raw capture file. Same as **File → Export Backup…** (⇧⌘B). |
| Import backup… | Compares a backup `.zip` with the library, lets you resolve conflicts pickup by pickup, then merges it. See [Backup files](user-guide.md#backup-files). |
| Restore… | Restores the database and lists from one of the automatic backups. A backup of the current state is taken first. |

## Using a different settings file

Set the environment variable `PICKUPLAB_CONFIG` to use another settings file, for example to keep a separate demo library:

```sh
PICKUPLAB_CONFIG=~/pickuplab-demo/config.json "/Applications/Pickup Lab.app/Contents/MacOS/PickupLab"
```

The file is created with default settings if it doesn't exist. Point its data folder somewhere other than your real library.
