# Changelog

## Unreleased

The first step towards 3.1.0, which brings the features of Tonefinder's own Windows builds (3.0.0 to 3.0.8) into the
shared app, on the Mac and on Windows. **There is no shared 3.0:** the number goes
from 2.0.0 to 3.1.0 to avoid confusion with those builds.

- **Made with Tonewinder**. Pickup Lab is now a collaboration with [Tonewinder](https://tonewinder.es/), the makers of
  the Tonefinder. Their logo is beside ours in the sidebar, and a new **About Pickup Lab** window (the Pickup Lab menu on
  a Mac, the **?** menu on Windows) shows the version and who makes the app.
- **Checks your Tonefinder's software**. Direct Control and Batch Measurement need Tonefinder software TF_43 (Direct Control 3.0.2) or later.
  Pickup Lab asks for the version first whenever it connects, and keeps those two pages greyed out until it's new
  enough. If yours is too old, a message says so and offers the update. Everything else works as before.
  The version is shown under the Tonefinder's address in the sidebar, so you can quote it when you ask for help.
- **Fixed: no update message for a Tonefinder with TF_42.** The two pages were greyed out, but the message with
  **Update device** didn't open, because TF_42 doesn't answer the version question. (This was in preview 3.)
- **Update device**: Pickup Lab can install that software for you. Press **Update device** in the message: it downloads the
  file, checks that it is exactly the expected one, sends it to the Tonefinder, and waits for it to restart. The
  download and the steps to do it yourself are still there.
- **Fixed: a preview's version number was cut off** beside the app name in the sidebar.
- **Tone DNA radars match the Tonefinder's screen**. Brightness points right, then Clarity,
  Compression, Attack and Body follow clockwise. The ratings are the same as before. Small radars now have
  three-letter axis names, and hovering over a library card's radar shows all five values.
- **Direct Control**. Start a pickup or guitar test on the Tonefinder from your computer; the result comes straight into
  your library. Needs Tonefinder software TF_43 (Direct Control 3.0.2) or later. A start is sent only once, syncing waits meanwhile, and a
  result that's late can be fetched later. If the Tonefinder refuses to start, you see its own reason, such as "Connect
  the exciter before measuring."
- **Batch Measurement**. Measure a run of pickups against a reference, one after another with the space bar, and see PASS
  or FAIL for each. Pickups can be measured again, and a batch can be stopped and continued. **Previous batches**
  opens the summary of every batch: the master, its tolerances, and every pickup with its result, the reason it failed
  and any retests. A chart shows how each reading is spread across the batch. Batches are kept in the data folder (`batches/`), in backup files and in the automatic snapshots.
- **A sound when a measurement ends**, in Batch Measurement and Direct Control, so you needn't watch the screen: rising
  notes for a pass, falling notes for a fail, and three low notes if there's no result. You can turn it off in Settings.
- **Clean up batches**. Delete a batch's files from the Tonefinder, its pickups from your library, or both, for one batch
  or several. You see every name first, masters are never deleted, and the library is backed up before it changes.
- **A PDF report on a whole batch**, with every result, then all checked values with their average and spread.
- **Labels and certificates**. Print box labels with a QR code on Avery sheets (nine A4 and five US Letter sizes), or a
  certificate for each pickup. Choose a batch, or only its passes, for one label per pickup. You can start part-way
  down a used sheet.
- **A Paperwork section in the sidebar** holds Reports and Labels.
- **Batch pickups stay out of the way**. The Library, Tone Map, Find Similar, Sound Target and Pickup Pairing leave
  them out unless you tick **Include batch pickups**. Searching or filtering the Library still finds them.
- **A report for each pickup in a batch**. Press **Report for each pickup…** on a batch's summary, or
  choose it under the batch on the Reports page, to save a separate PDF for every pickup, or only for those that passed.
  Each has the pickup's result against the batch's own master and tolerances. They go in a folder of their own.
- **Easier to choose a pickup**. Reports, Compare, Quality Control, Find Similar, Sound Target and
  Load Simulator had one long menu of every pickup. They now open a list with a search box and groups you can open and
  close: your pickups, each batch and the samples. Batch pickups show their result. In Reports, Compare and Load
  Simulator the list stays open so you can tick several.
- **Repeat captures are filed the way Tonefinder's builds do it**. A different capture with the same
  name and measurement day is saved as `raw/<date>/versions/2/G_PAF.txt` instead of `G_PAF (2).txt`. Files already in
  your library aren't moved or renamed, and both kinds are read.
- **Fixed: rebuilding from the raw files could number versions in the wrong order** when a capture had repeats from the
  same day.
- **Fixed: an unnecessary library backup** when syncing a file you had already imported by hand.
- **Fixed: a raw file whose real name ends like `__1a2b3c4d`** is no longer renamed when the library is opened.
- **Fixed: the sidebar could highlight the wrong page on Windows.** Choosing another page, then cancelling to keep
  unsaved changes to a pickup, left the other page highlighted.

## 2.0.0

The first full release of the Windows app, and of the work shared as the 0.4.0 previews.

- **Sample pickups built in.** Both apps now come with 54 pickups from the Tonefinder reference library, so a new
  library has something to compare with before the first sync. They have a purple **SAMPLE** badge, are read-only
  (no editing, Bulk Edit, split, merge or re-sync) and can't be hidden or deleted. Archive them one at a time from
  the pickup page, or all at once from the **Samples** menu on **Hidden & Archived** (**Restore samples** brings
  them back). Archived samples aren't counted in the sidebar's Hidden & Archived number. Samples are never written
  to your data folder; only the list of archived ones is (`db/samples.json`). Once you have your own pickups, the
  Tone Map's Output scale is based on them alone, and capture counts and dropdown checks only count your own.
  **Hide sample data** on the Library page leaves all of them out of every page until you untick it, as an
  alternative to archiving.
- **Raw captures keep their analyser file name.** A downloaded capture is saved as `raw/<date measured>/G_PAF.txt`
  instead of `G_PAF__3f9a1c2b.txt`. A re-measurement with the same name on the same day is saved as
  `G_PAF (2).txt`. Raw files saved by earlier versions are renamed the same way when the library is opened (a
  backup of the library is taken first; the files' contents are untouched).
- **The version is shown next to the name** at the top of the sidebar, and the Windows downloads now carry it in
  their file names too (`PickupLab-Windows-x64-<version>.zip`), as the Mac's already did. The unversioned names are
  still attached to each release, so existing download links keep working.
- **Pairing for three-pickup guitars.** **Neck / Bridge Pairing** is now **Pickup Pairing**, with a **Two pickups /
  Three pickups** switch. Three pickups suggests neck / middle / bridge sets (for a Stratocaster, say), scored on an
  even step in output from bridge to neck, tone that brightens towards the bridge, and matching compression.
- **Reports take up to ten pickups.** The Comparison page has four more colours, the key lines up five names to a row,
  and with more than four pickups the measurement table moves to a page of its own, in blocks of five pickups, so
  everything stays readable; long names wrap onto a second line instead of being cut short. With more than five pickups the chart leaves out its peak labels (they'd pile up on top of
  each other); the key figures give the same numbers.
- **Loaded or unloaded curves on the report's Comparison page.** Choose **Curves: Loaded / Unloaded** under
  **Comparison**. Pickups measured only in the guitar have no unloaded curve; they're listed under the chart instead.
- **Hide or archive several pickups from Bulk Edit.** Select rows, then choose **Move…** › **Hide from Library** or
  **Archive**, or right-click the selection. They go to Hidden & Archived straight away, where they can be brought
  back or deleted.
- **Estimated Tone DNA no longer changes when the samples are hidden.** When fewer than four of your captures have
  analyser ratings, Pickup Lab estimates Tone DNA with a fixed formula. That formula compared each pickup with the
  rest of the library, so hiding the samples (or adding a pickup) moved every estimate. It now compares with the
  built-in sample pickups, which never change, so an estimate stays put. Estimates in such libraries will differ
  from earlier versions. Libraries with enough rated captures are calibrated against those as before.
- **Tone Map with nothing to plot** now says so (and why) instead of showing an empty chart; on Windows the empty
  chart's axis was a stack of overlapping labels.
- **Text in a data field is read as no value.** "n.a.", "Pending" and the like, or text with no number in a numeric
  construction field (a fill factor of "by hand"), now count as not set, shown as "—" and left out of
  calculations, instead of appearing as values or as values missing from your dropdown lists. Notes that aren't the
  analyser's own checks are no longer listed as test integrity flags. Raw files are unchanged.
- **One spelling per value.** An analyser value that isn't in your dropdown list (such as a pickup type of "single",
  "Single" or "SINGLE") is now shown with one spelling across the library, so the Library filters and the Tone Map
  key list it once instead of three times. The analyser's own text is kept, and the pickup page's "not in the list"
  note still quotes it.
- **Re-sync a pickup from the analyser.** **Re-sync from Analyser…** on a pickup's page downloads its file again,
  adds the analyser's copy as the newest version if it differs, and clears the construction values you've entered so
  the analyser's show. It lists what it will replace and asks first, takes a backup, and changes nothing if the
  analyser can't be reached. Name, notes, tags and earlier versions are kept.
- **Put a split pickup back together.** When other versions of a pickup's analyser file are in another pickup (after
  **Split off**, say), the pickup's page says so, with **Merge into this pickup**.

- **Wire insulation "ENAMEL" is now read as Plain enamel**, so it no longer shows as a value that isn't in the list.
  Existing libraries pick this up without changes, and so will any spelling the app learns later: built-in aliases
  count even when your dropdown lists were saved before they were added. Your own aliases still take priority.
- **Fixed: an update accepted during a sync could be lost and then refuse to apply.** If you accepted an update
  (or edited, split or merged pickups) while a sync or full check was downloading, the sync saved the library as it
  was before and undid it. An accepted update then came back as waiting, with its copy already gone, and every
  Accept failed because the file was missing. Syncs now keep whatever you do while they run, in both apps.
- **Accept update no longer gets stuck.** If the waiting copy is missing or has changed, it uses the identical copy
  already in `raw/`. If there's none, the update is cleared and the file is fetched from the analyser again and
  offered again. One update that can't be applied no longer stops the others, and a backup is only taken when
  something is added, so failed attempts don't push older backups out.
- **Windows:** the Pickup Lab logo now shows beside the app name at the top of the sidebar, as on the Mac.
  `PickupLab.exe`, its window and its taskbar button have the Pickup Lab icon instead of the generic one.
- **Windows:** selected rows in Bulk Edit, Hidden & Archived, Device Files and Sync Log are now easy to read. They
  are highlighted in gold with white text, including the greyed measured values and status labels. Before, the
  text was white on a pale blue.
- **Tone Map names:** each pickup's name now sits above, below, beside or to the left of its point, wherever it
  fits without covering another point or name, and never past the edge of the chart. Far more names show where
  points are crowded. A name with no room is left off; hover over its point to see it.
- **Windows:** the main window now fits on the screen when it opens on a small screen or with large display
  scaling (150% and up). Before, its title bar could start above the top of the screen.
- **Windows:** on a narrow window the Load Simulator's results table now fits: its columns share the width, so
  **Peak level** is no longer cut off. The Sync Log's **Downloaded** heading shows in full at 150% scaling.
- **Pickup page chart:** now runs from 100 Hz to 20 kHz, and a new **dB range** menu under it chooses the level
  range: **−15 to +25 dB** (the new standard view, suggested by the Tonefinder's makers) or **Fit library** (the
  range used before, covering all your captures, so the whole treble roll-off shows). The choice is remembered, and
  report pickup pages follow it.
- **Moving around a zoomed chart:** on Windows, drag with the middle mouse button (press the wheel) to move the
  chart in any direction, including up and down the dB scale. On the Mac, swipe sideways with two fingers over a
  zoomed chart to move it along, hold ⌘ and scroll to zoom, or drag with the middle button of a three-button mouse.
  Shift-drag still works in both.
- **Library in the sidebar** now always goes back to the library, including from an open pickup (before, it
  stayed on the pickup, and on Windows clicking it again did nothing). Suggested by the Tonefinder's makers.
- **Pickup page layout:** the measured data now comes first. The frequency response chart and the measurements sit
  at the top (on the Mac the chart now uses the full width), and **Tone DNA** follows them as a smaller section.
  Click its heading to collapse it to one line of ratings; the choice is remembered. Suggested by the Tonefinder's
  makers.
- **Quality Control** (new section under Pickups): for pickup makers, checks a pickup against a reference pickup,
  like the Tonefinder's own Quality Control screen. It checks the same nine parameters in the same order and with
  the same names, starting with the Tonefinder's tolerances (±5 % or ±10 % of the reference). It shows each
  deviation and the quality global result (PASS / FAIL). Tolerances can be changed, given as an amount instead of a
  percentage, or added to Pickup Lab's other measurements. Suggested by the Tonefinder's makers.
- **PDF reports:** each pickup page now starts with the frequency response across the full page width, followed by
  the key figures, the other measurements and the construction details, with a small Tone DNA radar beside them.
  A new **Tone DNA on pickup pages** option leaves the radar out. A new optional **Quality Control** section adds a
  page for each pickup, checked against a reference you choose, with the PASS / FAIL result, the deviations and
  tolerances, and both responses. When no logo is set, the Reports page reminds you and opens Settings → Reports.
  Suggested by the Tonefinder's makers.
- **Preview builds:** pre-release versions can be shared for testing before a release. The sidebar shows their
  version in full (for example `Version 0.3.2-preview.1`) in both apps.

## 0.3.1

- **Find Similar** has a detail pane. Click a result, or use the arrow keys, to see the parts of its score, both frequency responses and both Tone DNA profiles, with **Open** and **Compare**. The selected result's ring is outlined. Rings show a percentage and are fainter for weaker matches. Screen readers read them as "n percent match".
- **Sound Target:** the radar is now at the top and larger, and you can drag its handles to shape the target. The sliders and the list follow along. The selected or hovered result is drawn over the target. A **Reset** button puts every axis back to 50.
- **Windows reports** are now drawn with SkiaSharp instead of QuestPDF. They look the same, and the preview is drawn by the same code as the PDF. Every library the Windows app uses now has an open-source licence, which code signing through SignPath needs.

## 0.3.0

Thanks to the Tonefinder team, whose Windows version suggested most of these.

- **Zoom into charts:** on frequency response charts (pickup page, Compare, Load Simulator), drag across the chart to highlight a frequency band and zoom to it. A trackpad pinch (Mac) or the mouse wheel (Windows) also zooms around the pointer. Shift-drag moves along; double-click or **Reset zoom** goes back. While zoomed, the dB scale fits what's in view and the frequency axis gets finer ticks.
- **Peak labels:** each curve's highest point is labelled with its frequency and level, on screen and in PDF reports. Labels of peaks close together stack instead of overlapping. Not on Compare's **Difference vs first** view.
- **Charts run to 20 kHz** instead of 10 kHz, on screen and in reports.
- **Faster sync:** each download finishes as soon as the whole file has arrived, instead of waiting for the analyser to close the connection.
- **Cancel a sync:** while syncing, the sidebar shows the time taken, files checked out of the total and new captures, with a **Cancel** button. Opening Settings or changing the device address also cancels a sync. Captures already downloaded are kept, and the Sync Log says how many files weren't checked.

## 0.2.0

- **The repository is now `mouldiwarp/pickup-lab`**, because it builds the Mac and Windows apps. Old links, including the download link, redirect to it.
- **Tone capacitor in µF:** the Load Simulator and Settings now show and take the tone capacitor in µF, as guitar builders talk about it (0.022 µF rather than 22 nF), with a **Common** list of the usual values from 0.01 to 0.22 µF. The limit is raised from 100 nF to 0.47 µF. Saved settings keep working.
- **Clear an override in one click:** a construction field you've changed on the pickup page has a ↩ button that goes back to the analyser's value.
- **Clearer archive wording:** the pickup page's button is now **Hide or archive…**. For an archived pickup it offers **Unarchive (back to library)**, and Hidden & Archived's **Unhide** button is now **Back to library**. The **Split off** tooltip says it unmerges a capture.
- **Last sync time always shown:** the sidebar status panel keeps the date and time of the last sync after you sync, not just after a relaunch.
- **Bolder ↑ ↓ markers** in the Compare table.
- **Tone Map labels no longer overlap:** names that would run into each other are left out; hover a point to see its name.
- **Docs cover Windows too:** settings, paths, shortcuts and **Report a Problem** now say what's different on Windows. Library search also matches capture file names, so a renamed pickup is still found by its old name; the user guide now says so.
- **Windows fixes from testing:** Bulk Edit's Status drop-down was empty and its column order wasn't always kept; Hidden & Archived rows showed white and now open on double-click, as on the Mac.
- **Windows (preview) catches up with the Mac:** the Library's **Possibly the same pickup** panel with **Merge** and an **Import files** button; on the pickup page, **Hide or archive…** and **Split off** for a capture; and the **Settings → Dropdowns** editor for values, aliases and archived values. On Windows you reorder values by dragging the grip at the start of a row, or with Alt+Up / Alt+Down. No change to the Mac app.
- **More tooltips:** hover over a control on any page (the Library, pickup page, Bulk Edit, Compare, the Explore tools, Reports, the device pages, the backup review window, the sidebar status panel and every Settings tab) for a short explanation. The Load Simulator's tooltips give units and typical values. The Mac and Windows apps use the same wording.
- **Windows version (preview):** a native Windows 10/11 app is being built in the same repository. It reads and writes the same data folder and backups as the Mac app, so a library moves between the two. See [Pickup Lab for Windows](docs/windows.md) and [PARITY.md](PARITY.md) for what's done. No change to the Mac app.
- **Help inside the app:** the user guide, troubleshooting and release notes now open in a Help window, with search, Back and Forward, and **Open in Browser**. They work offline. On a Mac, use the **Help** menu (**Pickup Lab Help** is ⌘?; there's also **Help for This Page**, **Search Help…**, **Release Notes**, **Troubleshooting**, **Online Documentation** and **Report a Problem…**). On Windows, the **?** button at the bottom of the sidebar has the same menu, and **F1** opens the help for the page you're on. Every page has a **?** button that opens its own help, and so does each Settings tab. On Windows the Help window needs the Microsoft Edge WebView2 Runtime, which Windows 10 and 11 normally have; without it, help opens on GitHub in your browser.

## 0.1.9

- **Core length and Core width:** two new construction fields (mm) for the size of the core the wire is wound on. Fill them in on the pickup page or in Bulk Edit; Pickup Designer uses them to work out the length of each turn.

## 0.1.8

- **Hide Bulk Edit columns:** a Columns button in the Bulk Edit toolbar lets you untick columns you don't need, such as Serial or Captured, and **Show All Columns** brings them back. Right-clicking a column heading works too. The choice, column order and widths are remembered between launches.

## 0.1.7

- **Change the device address from the sidebar:** click the address in the status panel to edit the address and port, **Test** the connection, and **Save** or **Save and Sync**. Useful when your router gives the Tonefinder a new address. You can paste `192.168.1.50:8080` or `http://192.168.1.50`. **Set up device…** opens the same box.
- **Archive button on the pickup page:** **Archive…** asks whether to archive or hide the pickup, or bring it back if it's already hidden or archived. Handy after re-testing a pickup under a new name.
- **Tone Map shows output:** **Output** is the new default X axis, estimated from inductance and shown as a percentage of your library's median pickup. The X menu lists Output, every measurement and the Tone DNA axes, and the axis fits the data instead of starting at zero.
- **Clearer Compare table:** the highest and lowest values in each row are marked ↑ and ↓ instead of gold and teal, which looked like the pickups' own colours.

## 0.1.6

- **Faster Bulk Edit:** the page opens in about half the time. Its Status and construction drop-downs are now native pop-up buttons that only rebuild their menus when the choices change, and the unsaved-changes marker is worked out once per table instead of once per row. They look and work as before.

## 0.1.5

- **Construction fields unlocked:** every construction field can now be edited, including turns, wire tension, fill factor and coil height that the analyser filled in. Your value overrides the analyser's; clear it to go back. The analyser's value is kept in the capture and raw file. Only measured values stay locked.
- **Polarity, guitar model and tags hidden:** they're no longer shown on the pickup page, in Bulk Edit, in reports or in Settings → Dropdowns, but they're still stored (and still imported from the analyser), searched and included in backups.
- **Response charts trimmed to 10 kHz, on one shared scale:** measured frequency-response charts (library cards, pickup page, PDF report pages) now stop at 10 kHz and use the same dB axis for every pickup. The top is your library's largest peak (loaded or unloaded, up to 10 kHz) plus 25%; the bottom is its lowest level, rounded down to a 6 dB step. The scale updates as captures are added.

## 0.1.4

- **Library sorting:** sort the cards by date, name, construction, any measured value (resistance, inductance, capacitance, resonances, Q, peak level, magnet strength) or Tone DNA axis, ascending or descending. The value being sorted on is shown on each card. The choice is remembered.
- **Version in the sidebar:** the version and build number are shown under "Built for the Tonefinder".
- **Backup files:** File → Export Backup… (⇧⌘B) saves a date-and-time-stamped `.zip` of the whole library, including raw captures. File → Import Backup… shows what would change, lets you choose Keep mine or Use backup for each conflicting pickup (default: newest wins) and whether to restore captures you deleted, then merges it. Nothing is removed, and a snapshot is taken first.
- **Column sorting in tables:** click a column title in Bulk Edit, Hidden & Archived or Device Files to sort by it, and click again to reverse. Blank values always go last. Bulk Edit also has a Captured date column.

## 0.1.3

- **Full check:** every 24 hours by default (configurable from 6 hours to weekly, or off) Pickup Lab downloads every file and compares checksums, so it also catches edits on the analyser that kept the file the same size. It waits for other syncs, skips the first 2 minutes after opening, and only reads from the device. **Full check now** runs one on demand.
- **Updates page and prompt:** a changed copy of a capture you already have is held, not applied. You're asked "Data change detected on NAME. Accept update?", with the changed values shown, and can accept, review or leave it for later. Accepting adds a new version and keeps your details; ignoring leaves the library as it is and doesn't ask about that version again. The prompt waits while Bulk Edit has unsaved changes.
- New settings in Device: **Full check** and **Ask before applying changed files**.

## 0.1.2

- **Tone DNA source is always shown:** Tone DNA is the Tonefinder's rating scale, so estimated ratings now say "Estimated by Pickup Lab … not a Tonefinder rating" on the pickup page, on Compare and in PDF reports, and device ratings say "Rated by the Tonefinder". The report glossary says the same.
- **Test:** a capture updated on the Tonefinder (for example with Tone DNA filled in later) syncs as a new version of the same pickup, and the library uses the Tonefinder's ratings in place of the estimate.

## 0.1.1

- **App icon:** a gold line-art humbucker with a resonant response curve.
- **Bulk Edit:** a table of every pickup's editable details, with "Set on selected" for changing many at once. Measured and device-supplied values are locked, here and on the pickup page, and the store refuses changes to them.
- **App name in the sidebar:** "Pickup Lab · Built for the Tonefinder", so it's clear which app is open in full screen.
- **Documentation:** a full user guide in [docs/](docs/README.md), with screenshots.
- `PICKUPLAB_CONFIG` environment variable to use a different settings file.

## 0.1.0

First public release.

- Incremental sync from the Tonefinder analyser, with untouched raw backups and versioning of re-measured files.
- Library with search queries, filters and "possibly the same pickup" merge suggestions.
- Pickup details with construction fields from editable dropdowns.
- Compare, Tone Map, Find Similar, Sound Target, Load Simulator (with treble bleed models) and Neck/Bridge Pairing.
- PDF reports for up to 3 pickups, with your own branding.
- Device Files page for deleting backed-up files from the analyser.
- Hide, archive and delete pickups from the library.
- Estimated Tone DNA when the analyser leaves it blank.
