# Device and sync

## How syncing works

1. Pickup Lab asks the analyser for its file list (`GET /serverFiles`). The list gives each file's name and exact size.
2. A file is **skipped without downloading** if the library already has a file with the same name and size.
3. Anything else is downloaded (`GET /<name>.txt`), one file at a time, and its SHA-256 hash is checked:
   - **Known hash:** already in the library, nothing changes.
   - **New file:** saved untouched to `raw/`, parsed, and added to the library.
   - **Same name, different contents** (the file was edited or re-measured on the analyser): held on the **Updates** page for you to accept or ignore. See [Changed files](#changed-files). If you turn off **Ask before applying changed files**, it's added straight away as a **new version** linked to the old one. Nothing is ever overwritten.
4. The result is written to the Sync Log, and a notification lists any new captures.

Syncing waits while a measurement started from [Direct Control or Batch Measurement](user-guide.md#direct-control) is running.

Syncs run when the app opens, every 10 minutes while it's open (configurable), and when you press **Sync now**.

While a sync runs, the sidebar shows how long it has been going, how many files it has checked out of how many, and how many are new. **Cancel** stops it after the file being downloaded: what's already downloaded is kept, and the Sync Log says how many files weren't checked. The next sync picks them up. Opening Settings or changing the device address also cancels a sync, so it never carries on against the old address. Checks that find nothing new, or find the analyser switched off, are shown in the sidebar but not added to the Sync Log.

## Changed files

### Full check

The regular check compares names and sizes, because that's all the analyser's file list gives. An edit that keeps the file the same size (for example one value changed to another of the same length) would slip past it.

A **full check** downloads every file and compares its SHA-256 checksum with your library, so it catches those too. It:

- runs every 24 hours by default (Settings → Device → Full check: 6, 12, 24 or 48 hours, weekly, or off)
- never runs in the first 2 minutes after the app opens, and waits for any sync in progress
- retries an hour later if the analyser is switched off
- can be run any time with **Full check now** on the Updates page or in Settings
- only reads from the analyser, like every other check

### Accepting or ignoring an update

When a file that's already in your library has changed on the analyser, Pickup Lab doesn't apply it straight away. It:

1. saves the new copy to the data folder's `incoming/` folder
2. lists it on the **Updates** page (with a count in the sidebar and an "update waiting" button in the status panel), showing each changed value as *in your library → on the device*, and whether the measured curve changed
3. asks **"Data change detected on NAME. Accept update?"** with **Accept update**, **Review…** and **Later**, plus a notification (inside the app on Windows) if notifications are on

If you have unsaved changes in Bulk Edit, the prompt waits until you've saved or discarded them, so it never interrupts an edit.

- **Accept update** adds the file as a **new version** of the same pickup: the raw copy moves into `raw/`, the library uses the new values, and your notes, tags and construction details are kept. The old version stays in the pickup's capture history.
- **Ignore** leaves the library unchanged. That exact version isn't offered again; its copy stays in `incoming/`. A later change to the same file is offered as normal.
- **Later** closes the prompt; the update stays on the Updates page.

A newer change to the same file replaces an older one that's still waiting. Brand-new files are always imported straight away.

It's safe to accept, edit or reorganise pickups while a sync or full check is running: what you do is kept.

If the copy waiting in `incoming/` has gone or been changed, **Accept update** uses an identical copy in `raw/` if there is one. If there isn't, the update is cleared and the file is fetched from the analyser again at once and offered again, so it never gets stuck.

### Re-syncing a pickup from the analyser

If a pickup's data has gone wrong in the library, **Re-sync from Analyser…** (on the pickup's page, beside
**Captures and versions**) makes it match the analyser again. It:

1. downloads the pickup's file (or files) from the analyser. These are ordinary reads; nothing on the analyser changes
2. adds the analyser's copy as the **newest version** of this pickup if it differs from every version in the library
   (earlier versions are kept). An update waiting for the same file is replaced by it
3. **clears every construction value you've entered for this pickup**, so the analyser's values show again

The name, maker, model, serial, guitar, notes and tags are kept, and so are earlier versions and the raw files.

This replaces your edits, so it asks first, listing each value you entered and what it will become. Unsaved changes
on the page are lost too. A backup is taken before anything changes; restore it from **Settings → Backups** to undo.
If the analyser can't be reached, or a file can't be downloaded, nothing changes. If the analyser's copy is already in
another pickup (after a split, say), it says so; use **Merge into this pickup** on the page to bring it back.

### The status panel

The panel at the bottom of the sidebar shows:

- the analyser's address, with a green dot when the last check reached it
- the Tonefinder's software, for example "TF_43 (Direct Control 3.0.2)", once it has answered. Older software shows its own name, such as "TF_42", or "Older software (no version given)" if it doesn't say
- the result of the last check (for example "0 new, 24 unchanged")
- when it last checked and when it will check next
- **N updates waiting**, when changed files are held for you (opens the Updates page)
- the number of captures in your library

The capture count can be higher than the number of files on the analyser. Your library keeps captures whose files you've since deleted from the device, including hidden and archived ones.

## Tonefinder software

**Direct Control** and **Batch Measurement** need Tonefinder software **TF_43 (Direct Control 3.0.2) or later**. Each time Pickup Lab connects, it first asks the Tonefinder which software it has. Both pages are greyed out until it answers with a version that is new enough. Tonewinder calls the software TF_43. The second number counts its Direct Control releases, and it is the one Pickup Lab compares. Software from before 3.0.2, such as TF_42, doesn't report a version there, so it counts as too old. Pickup Lab then asks for its name on another page, and shows you that. Everything else, including syncing, works with older software.

If yours is too old, a message says so and offers the update. You see it once each time you open Pickup Lab; **How to update…** on either page opens it again.

### Update device

1. Sync first, so that your library has a copy of every capture. Keep the Tonefinder switched on, and close to the Wi-Fi.
2. Press **Update device** in the message, then confirm.
3. Wait. It takes a few minutes. **Don't switch the Tonefinder off**, and leave Pickup Lab open.

Pickup Lab first checks that the Tonefinder is free and has software it knows how to update. Then it downloads the new software and compares it with a checksum built into the app. If the file isn't exactly the expected one, nothing is sent. The Tonefinder checks the file too before it uses it, then restarts by itself. Both pages are ready to use once it's back with the new version.

If the upload is cut off, the Tonefinder keeps the software it had. The software is sent once each time you press the button, and never again by itself.

> **Note:** Although the instructions expect the .bin and TFT versions to be the same, this is NOT required for this release.

### Update it yourself

1. Sync first, so that your library has a copy of every capture.
2. Press **Download TF_43** in the message, or get the file from its [download page](https://github.com/mouldiwarp/pickup-lab/releases/tag/tonefinder-3.0.2). You need only this one file.
3. Press **Open Tonefinder page** and sign in, as the Tonefinder's manual describes.
4. Under **1-Tonefinder Soft. Upgrade**, press **1-Choose File**, choose the file you downloaded, then press **Update**.
5. **Don't switch the Tonefinder off.** Wait until it has restarted, which can take a minute or two.
6. Press **Check again** in the message, or **Sync now**. Both pages are then ready to use.

If the Tonefinder doesn't start after an update, write to Tonewinder at info@tonewinder.es. There is a way to recover it.

## What Pickup Lab sends to the analyser

The analyser's web interface has pages for firmware upgrades, resets and clock changes. Pickup Lab never uses the reset and clock pages, and uses the upgrade page only when you press **Update device**. It can only send the eight requests below, and refuses everything else in code. Syncing uses the first two, after asking for the software version.

| Request | Used for |
| --- | --- |
| `GET /serverFiles` | Reading the file list |
| `GET /<name>.txt` | Downloading one capture |
| `POST /delete` with one file name | Deleting a file, only from the Device Files page or when you clean up batches, after you confirm |
| `GET /pickupLab/control` | Asking which software the Tonefinder has, whether it's free, or what became of a measurement |
| `POST /pickupLab/start` | Starting one measurement, only when you press the button on Direct Control or Batch Measurement |
| `POST /pickupLab/ack` | Telling the Tonefinder that a result has arrived |
| `GET /firmware_status` | Asking which software it has, when the request above doesn't say (software from before 3.0.2), and before **Update device** installs anything |
| `POST /update` | Installing new Tonefinder software, only when you press **Update device** and confirm |

The three `/pickupLab` requests are Tonefinder's own Direct Control commands, made for Pickup Lab. They need [Tonefinder software TF_43 (Direct Control 3.0.2) or later](#tonefinder-software); with older software, Pickup Lab says so and starts nothing. A start is sent once and never repeated, even if the answer is lost.

The analyser's login page is only checked inside the browser, so Pickup Lab sends no username or password.

Some capture names contain `#` (for example `GIBSON_BURST2_#1.txt`). The analyser only serves these when `#` is sent as-is, which standard URL libraries won't do. Pickup Lab therefore speaks plain HTTP/1.0 over a socket.

## Deleting files from the analyser

The analyser has limited storage. Once captures are safely copied, you can delete them from the **Device Files** page.

1. Open **Device Files**. Each file shows its size, its **Local backup** status and the pickup record it belongs to.
2. Select the files to delete and press **Delete from device…**.
3. The confirmation lists exactly which files will be deleted. Choose what happens to the matching library records:
   - **Hide in library** (default)
   - **Archive in library**
   - **Leave in library**
4. Confirm.

Safety checks:

- A file is only deleted if its local raw backup matches what was downloaded, **byte for byte** (SHA-256). Files without a verified backup are skipped and listed as such.
- After deleting, the app reads the file list again to confirm the files have gone.
- Every deletion is recorded in the Sync Log.
- Nothing is removed from your computer: the raw backup, the capture and your notes all stay.

To delete the files of whole batches, use [Clean up…](user-guide.md#clean-up-batches) on Batch Measurement. The same checks apply.

The other buttons on the page, **Hide records** and **Archive records**, only change your library. They don't touch the analyser.
