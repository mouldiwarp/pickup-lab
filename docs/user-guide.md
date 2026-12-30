# User guide

- [Library](#library)
- [Pickup details](#pickup-details)
- [Bulk Edit](#bulk-edit)
- [Compare](#compare)
- [Quality Control](#quality-control)
- [Reports](#reports)
- [Labels and certificates](#labels-and-certificates)
- [Hide, archive and delete](#hide-archive-and-delete)
- [Explore tools](#explore-tools)
- [Device pages](#device-pages)
- [Captures, pickups and in-guitar tests](#captures-pickups-and-in-guitar-tests)
- [Tone DNA](#tone-dna)

## Library

![Library](images/library.png)

One card per pickup. Each card shows:

- the name, type, position and magnet
- a mini frequency response. **Solid** is the loaded curve, **dashed** is unloaded.
- a mini Tone DNA radar. **Solid** means the analyser supplied the ratings; **dashed** (with an **est. DNA** badge) means Pickup Lab estimated them. See [Tone DNA](#tone-dna).
- DC resistance (R), inductance (L) and loaded resonance (or in-guitar resonance)
- the capture date, and **Compare** / **Report** buttons that add the pickup to those pages

In-guitar pickups have an amber **IN GUITAR** badge, and pickups with only in-guitar captures get an amber outline.

Click a card to open the [pickup details](#pickup-details). Right-click a card to hide or archive it.

### Sample pickups

Pickup Lab comes with 54 pickups from the Tonefinder reference library (Strat, Tele, Gibson, Gretsch, bass and others), so there's something to compare with before your first sync. They're marked with a purple **SAMPLE** badge on their card and pickup page, and tagged **Sample**.

- **They're read-only.** Their name, construction, notes and tags can't be edited, and they're left out of Bulk Edit. They have no raw file, can't be split, merged or re-synced, and don't change your settings' dropdown lists.
- **Use them like any other pickup:** in Compare, Find Similar, Sound Target, Pairing and reports. Their Tone DNA is Pickup Lab's estimate (dashed), and they don't change how Pickup Lab estimates your own pickups.
- **Archive them when you don't need them**, one at a time from the pickup page, or all at once from the **Samples** menu on the **Hidden & Archived** page (**Archive all samples**; **Restore samples** brings them back). They can't be hidden or deleted.
- **Or hide them all at once:** tick **Hide sample data** on the Library page and they're left out of every page (the library, Compare, the explore tools, reports and Hidden & Archived) until you untick it. Archived samples stay archived.
- **Archived samples aren't counted** in the sidebar's Hidden & Archived number, which counts only your own pickups.
- Once you have pickups of your own, the Tone Map's Output scale uses only yours, so the samples don't move it.
- If you import a file that's identical to a sample, your copy replaces the sample.

Samples are built into the app and are never written to your data folder: backups, exports and Pickup Designer only see your own pickups. Only the list of archived samples and the **Hide sample data** setting are saved (`db/samples.json`).

Some sample files are incomplete. Where a field holds text instead of a value ("n.a.", "Pending", a fill factor of "by hand"), Pickup Lab treats it as not set: it shows "—" and is left out of averages, the Tone Map, similarity and Quality Control. It isn't read as 0, which would look like a real measurement. The same goes for your own captures.

### Pickups from a batch

A [batch](#batch-measurement) can hold dozens of nearly identical pickups, which would hide everything else. So the Library and the [Explore tools](#explore-tools) leave them out until you tick **Include batch pickups**; the setting is shared by all of these pages. **Searching or filtering** the Library always finds them, and Compare, Quality Control, Reports and Labels can all use them. The reference the batch was checked against stays in the Library.

A batch pickup's page has a link to its batch.

### Sorting

The **Sort** menu in the toolbar orders the cards by:

- **General:** date captured, name, pickup type, position, magnet, wire gauge or maker
- **Measured:** DC resistance, inductance, self capacitance, loaded resonance, loaded peak level, loaded Q, unloaded resonance, unloaded Q or magnet strength
- **Tone DNA:** brightness, clarity, compression, attack or body

The arrow next to it flips between ascending and descending. Picking a key starts in its natural direction: highest or newest first for measurements and dates, A–Z for text. Pickups with no value for the key always go to the end. When you sort by a value the card doesn't normally show (for example Q or a Tone DNA axis), it's added to each card in gold. Your choice is remembered.

### Filters

The bar under the search box filters by **All / Bench / In guitar**, pickup type, position, magnet and wire gauge. The count on the right shows how many pickups match.

### Search and queries

Type plain words to match names, construction details, tags, notes, capture comments and capture file names. File names keep the name the pickup was captured under, so a pickup you have renamed is still found by its old name. Add comparisons to filter on measurements. All terms must match.

```
humbucker L>5 R<9k fres:2k-3k bright>=50 alnico
```

| Field | Meaning | Unit |
| --- | --- | --- |
| `L` | Inductance | H |
| `R` | DC resistance at 20 °C | Ω |
| `C` | Self capacitance | pF |
| `fres`, `f`, `lrf` | Loaded resonant frequency | Hz |
| `f0`, `srf` | Unloaded (self) resonant frequency | Hz |
| `peak` | Loaded resonant peak | dB |
| `q` / `q0` / `sq` | Loaded Q / unloaded Q / series Q | |
| `g`, `gauss` | Magnet strength | G |
| `bright`, `clarity`, `comp`, `attack`, `body` | Tone DNA axes | 0–100 |

Operators: `>`, `<`, `>=`, `<=`, `=` (within 5%), and `:a-b` for a range. Numbers accept `k` (×1000) and `m` (÷1000), so `R<9k` and `fres:2k-3k` work. Press the **?** button at the right of the search box for a reminder.

### Possibly the same pickup

When two pickups look like the same physical pickup (for example `G_PAF` and `PAF_BRIDGE`, an in-guitar and a bench capture, or two repeat measurements), a banner suggests merging them. Nothing is merged unless you press **Merge**.

## Pickup details

Click a library card to open a pickup. To go back, click **Library** in the sidebar or the back arrow beside the
pickup's name. Choosing **Library** in the sidebar (or **Go → Library**, ⌘1, on the Mac) always shows the library itself. The page shows:

- **Frequency response:** unloaded and loaded curves, plus the in-guitar curve if there is one. The chart runs from 100 Hz to 20 kHz (below 100 Hz every pickup is flat). The **dB range** menu under it sets the level range, the same for every pickup so you can compare them by eye:
  - **−15 to +25 dB** (the standard view): the resonant peak at a good size. Curves that fall below −15 dB in the top octaves run along the bottom edge.
  - **Fit library:** one range covering all your captures (the lowest level to the largest peak plus 25%), so the whole treble roll-off shows.

  Pickup Lab remembers the choice, and the pickup pages of reports use it too. Each curve's highest point is labelled
  with its frequency and level; labels of peaks close together stack. See [Zooming a chart](#zooming-a-chart)
- **All measurements** with units: DC resistance (measured and at 20 °C), inductance, self capacitance, unloaded and loaded resonance, peak levels, Q values, peak loss under load, temperature and more
- **Test integrity** chips from the analyser (green when OK, amber for warnings)
- **Tone DNA:** a radar and the five ratings, after the measurements. Click its heading to collapse it to a single
  line of ratings; Pickup Lab remembers this for every pickup. See [Tone DNA](#tone-dna)
- **Details:** name, status, maker, model, serial, guitar and notes
- **Construction:** type, position, magnet type and shape, wire gauge, insulation, turns, winding mode, coil material, cover, baseplate, potting and more. Choices come from the dropdown lists in **Settings → Dropdowns**.
- **Captures and versions:** every capture linked to this pickup, including re-measurements and each re-saved
  version of its analyser file. **Split off** moves one capture out into a pickup of its own. If other versions of this
  pickup's file are in a different pickup (after a split, say), a row says so with **Merge into this pickup**, which
  puts them back together. **Re-sync from Analyser…** makes the pickup match the analyser again; see
  [Re-syncing a pickup](device-and-sync.md#re-syncing-a-pickup-from-the-analyser)
- A **Hide or archive…** button that asks whether to archive or hide the pickup. If it's already hidden or archived, the button shows its status and offers **Unhide** or **Unarchive (back to library)**, and a menu to add it to Compare or a report

Polarity, guitar model and tags aren't shown. Pickup Lab still stores them, including what the analyser recorded, so nothing is lost and they still travel in backups.

### What you can and can't edit

Measured values are shown with a 🔒 lock and **cannot be edited** anywhere in the app: DC resistance, inductance, capacitance, resonances, Q, peak levels and magnet strength.

Every construction field can be edited, including turns, wire tension, fill factor and coil height. **Core length** and **Core width** are the size of the core the wire is wound on, in millimetres (one coil's core on a humbucker). The analyser doesn't record them; Pickup Designer uses them to work out how long each turn of wire is. Where the analyser recorded a value, it's shown as the placeholder (and in the tooltip). Typing or picking a value overrides it; clearing the field goes back to the analyser's value. The analyser's original value is never changed: it stays in the capture and the raw file.

### Zooming a chart

Frequency response charts (pickup page, Compare, Load Simulator) zoom in on frequency:

- **Drag across the chart** to highlight a frequency band; when you let go, the chart zooms to it. Drag again to zoom further in.
- **Mac:** you can also pinch on a trackpad, or hold **⌘** and scroll, to zoom around the pointer. Plain scrolling doesn't zoom, so a Magic Mouse or trackpad scrolls the page as usual.
- **Windows:** you can also turn the mouse wheel to zoom around the pointer.
- **Shift-drag** moves a zoomed chart along.
- **Mac:** swiping sideways with two fingers over a zoomed chart (trackpad or Magic Mouse) also moves it along, and so does dragging with the middle button of a three-button mouse.
- **Windows:** dragging with the middle mouse button (press the wheel and drag) moves the chart in any direction: along the frequencies when zoomed in, and up or down the dB scale. Once you've moved it up or down, the dB scale stays where you put it until you reset the zoom.
- Double-click or **Reset zoom** goes back to the whole chart (100 Hz – 20 kHz on the pickup page, 20 Hz – 20 kHz elsewhere) (on Windows also right-click → **Reset zoom**).

While zoomed in, the dB scale fits the curves in view (unless you've moved it up or down on Windows), so small differences are easier to see, and the peak labels show the highest point in view. Printed reports always show the whole range. On the **Difference vs first** view of Compare, curves aren't labelled, because their highest point isn't a resonance.

## Bulk Edit

![Bulk Edit](images/bulkedit.png)

A table of every pickup's editable details, for tidying up many pickups at once.

- **Edit in place:** click a cell to change it.
- **Set on N selected:** select rows (⇧-click or ⌘-click; Shift-click or Ctrl-click on Windows), choose a field and a value, then press **Apply**. Choosing an empty value clears your override, so the analyser's value is used again.
- **Hide or archive several pickups at once:** select them, then choose **Move…** › **Hide from Library** or **Archive** (or right-click the selection). This happens straight away, with no need to save. They move to the **Hidden & Archived** page, where you can bring them back or delete them for good. With **Include hidden & archived** on, **Back to Library** restores them.
- **Unsaved rows** have a gold dot. Nothing is written until you press **Save changes** (⌘S, Ctrl+S on Windows). **Discard** throws away unsaved edits.
- **Sort** by any column, as in a spreadsheet: click a column title to sort by it, and click it again to reverse. Numbers sort by value, text in natural order ("Coil 2" before "Coil 10"), and blank cells always go to the bottom. Rows re-sort when you save, not while you type.
- **Filter** the table with the search box. The **Include hidden & archived** switch adds those pickups.
- **Choose columns:** the table button in the toolbar lists every column with a tick. Untick one to hide it, or use **Show All Columns** to bring them all back. The button shows how many are hidden. You can also right-click a column heading. Name always stays. Your choice, column order and widths are remembered.

Measured values are locked here too, and the storage layer never changes them. A backup of the database is taken before every save.

## Choosing pickups

Compare, Quality Control, Reports, Find Similar, Sound Target and Load Simulator all use the same list to choose a pickup:

- **Groups:** your own pickups, one group for each batch, and the samples. Click a group to open or close it.
- **In a batch**, the master comes first, then the pickups in serial order with their results. If a pickup was measured more than once, its latest measurement is listed first and the earlier ones are marked under it.
- **Search** by name, batch, magnet, maker or measurement (`L>5`), as in the Library. Press Return to take the first match.
- **In Reports, Compare and Load Simulator** the list stays open while you tick several pickups. Untick one to remove it.

## Compare

![Compare](images/compare.png)

Compare up to 6 pickups. Add them with **Choose pickups…** ([how the list works](#choosing-pickups)), or with the **Compare** button on library cards.

- **Curve:** show the loaded (or in-guitar) curves, or the unloaded curves
- **Normalise at 1 kHz:** shifts every curve to 0 dB at 1 kHz so differences in shape are easier to see
- **Difference vs first:** plots each pickup as the difference from the first one
- **Tone DNA:** overlaid radars
- **Measurements:** a side-by-side table. Column headings use each pickup's chart colour. In each row the highest value has ↑ and the lowest ↓.

Remove a pickup with the ✕ on its chip, or press **Clear**.

## Quality Control

For pickup makers: check a pickup you have wound against a **reference** pickup (your approved master, or the first
good unit of a model). It works like the Tonefinder's own Quality Control screen: the same nine parameters, in the
same order, each with a ± tolerance.

- **Reference** and **Check:** choose the two pickups. The ⇄ button swaps them. Both choices are remembered.
- **Quality global result:** **PASS** when every checked parameter is within its tolerance, **FAIL** when any is
  outside it, and **INCOMPLETE** when a checked parameter is missing from either capture.
- **Table:** for each parameter, the reference value, the tolerance, the sample value (the pickup being checked),
  the deviation (as an amount and as a percentage of the reference) and the acceptance result.
- **Parameters checked:** resistance, inductance, capacitance, unloaded resonant frequency, unloaded gain peak,
  unloaded Q factor, loaded resonant frequency, loaded gain peak and loaded Q factor, as on the Tonefinder. Pickup
  Lab's other measurements (such as Series Q and the magnet reading) are listed after them for information.
- **Tolerance (±):** tick a parameter to check it, then set how far it may be from the reference. Like the
  Tonefinder, the starting tolerances are percentages of the reference value: ±5 % for resistance, inductance and
  the two resonant frequencies, and ±10 % for the rest. You can also give a tolerance as an amount in the
  parameter's own unit (resistance in kΩ). Unticked parameters are shown for information only.
  **Default tolerances** puts back the starting values.

Pickup Lab compares like with like: bench captures with bench captures, and in-guitar captures with in-guitar
captures. If one pickup only has a bench capture and the other only an in-guitar one, the page warns you, because
the guitar's load moves the resonance and its height. In-guitar captures have no unloaded values, so those rows are
left out.

Tolerances are kept on this computer, not in the data folder. Pickup Lab can't read the tolerances set on the
Tonefinder itself, so if you have changed them there, set the same values here.

To give a customer the result, turn on **Quality Control** on the [Reports](#reports) page: the PDF then has a
Quality Control page for each pickup in it.

## Reports

![Reports](images/reports.png)

Make a PDF for 1 to 10 pickups, for example to ship with a build or to compare a batch.

1. Add pickups with the **Report** button on library cards, or with **Choose pickups…** on the Reports page ([how the list works](#choosing-pickups)).
2. Fill in the build details: customer or build name, guitar, serial, and a short voicing note.
3. Choose the sections to include, then press **Export PDF**.

The PDF contains:

- **Cover:** your logo and company name (from Settings), the build details and date
- **One page per pickup:** the frequency response across the full width of the page, then a key-figures table (resonant peak, peak boost and Q for unloaded, loaded and in-guitar, plus DC resistance and inductance), the other measurements and the construction details. A small Tone DNA radar sits beside the construction details; untick **Tone DNA on pickup pages** for pages of measured data only.
- **Comparison** (2 to 10 pickups): overlaid curves, a Tone DNA radar and a measurement table. Under the option, choose **Loaded** or **Unloaded** curves. Loaded includes a cable and amp style load and is closest to what you hear; unloaded is the pickup on its own. A pickup measured only in the guitar has no unloaded curve, so it's left off that chart, with a note. With more than four pickups, the measurement table moves to a page of its own, five pickups to a block; with more than five, the chart leaves out its peak labels and the table gives those numbers.
- **In a typical guitar:** the pickups modelled with the default guitar circuit from **Settings → Load model**
- **Glossary** of the measurements, and your sign-off line
- **Quality Control** (off unless you turn it on): one page for each pickup in the report, checked against the **Reference** you choose under the option (it starts as the reference on the [Quality Control](#quality-control) page and need not be in the report). Each page shows the quality global result (PASS, FAIL or INCOMPLETE), a table of reference and sample values with the tolerance, deviation and acceptance result for each parameter, and both responses overlaid. The tolerances are the ones set on the Quality Control page, and they are saved with the report.

### One report for each pickup in a batch

Makes a separate PDF for every pickup in a [batch](#batch-measurement), so each one can go out with its own pickup.

1. Open the batch and press **Report for each pickup…**. Or on the Reports page, open the batch under **Choose pickups…** and choose **One report for each pickup…**.
2. Choose **All measured** or **Passed only**. A pickup that was measured more than once gets one report, from its latest measurement, under its own name (`STRAT_002`, not `STRAT_002_R2`).
3. Fill in the details and choose the sections. They're the same in every report. There is no **Serial** box, because one number can't be right for them all.
4. Look through the reports with the arrows above the preview, then press **Export**. You can stop part-way; the PDFs already made are kept.

**Quality Control** is on to start with. It shows the pickup's result in the batch, using the master's values and tolerances from when the batch started. Untick it for reports without results.

The PDFs are named after the pickups and saved in a new folder, such as `2026-12-16_1430_STRAT_B`, in the reports folder. **Previous reports** lists the whole run as one entry.

Every export gets its own date-and-time-stamped file in the reports folder, so earlier reports are never overwritten. **Previous reports** lists them.

Paper size (A4 or US Letter), logo, company name, footer and sign-off are set in **Settings → Reports**. New installs have no branding. Until a logo is set, the Reports page shows a reminder with an **Open Settings** button that goes straight there.

## Labels and certificates

![Labels](images/labels.png)

Makes box labels with a QR code, or a certificate for each pickup, as a PDF to print. It works like a mail merge: choose the pickups, choose the sheet, and each pickup gets its own label.

1. Under **Show**, choose a batch, or leave it on **All pickups**. For a batch, **Passed only** leaves out the rest.
2. Press **Select shown** to tick everything in the list, or tick pickups one by one. **Labels for PASS** on a batch's summary does both steps for you, and **Label** on a pickup's page starts with that pickup.
3. Check the **serial numbers**. A pickup without one gets its name; a batch pickup gets its number in the batch (`STRAT_002`, also when it was measured again as `STRAT_002_R2`). You can type over them. They're saved with the pickups when you export, after a backup of the library.
4. Choose the sheet and press **Export labels**.

**Print at 100 % or "actual size".** "Fit to page" shrinks the sheet and the labels no longer line up.

### Label sheets

Choose the product number on your pack. Many other makers print the matching Avery number.

| A4 | Size | Per sheet |
| --- | --- | --- |
| L7159 | 63.5 × 33.9 mm | 24 |
| L7160 | 63.5 × 38.1 mm | 21 |
| 3474 | 70 × 37 mm | 24 |
| L7161 | 63.5 × 46.6 mm | 18 |
| L7162 | 99.1 × 33.9 mm | 16 |
| L7163 | 99.1 × 38.1 mm | 14 |
| L7173 | 99.1 × 57 mm | 10 |
| 3425 | 105 × 57 mm | 10 |
| L7165 | 99.1 × 67.7 mm | 8 |

| US Letter | Size | Per sheet |
| --- | --- | --- |
| 5160 | 2⅝ × 1 in | 30 |
| 5161 | 4 × 1 in | 20 |
| 5162 | 4 × 1⅓ in | 14 |
| 5163 | 4 × 2 in | 10 |
| 5164 | 4 × 3⅓ in | 6 |

- **Start at label** uses up a part-used sheet. Count along each row from the top left.
- **Outlines** draws the edge of each label. Print one sheet on plain paper first and hold it against your labels.
- **Move right / down** corrects a printer that's slightly out, up to 20 mm. It's remembered, and so is the sheet.

### What's on a label

Your logo (or company name), the model, serial number, DC resistance, inductance, loaded peak, date measured and a QR code. The text is made as large as the label allows. If a pickup has no model, the label shows the **Model** you type on this page, or else its type and position.

The **QR code** holds the same figures as plain text, so any phone can show them without an app, an account or a website. Nothing about the customer is in it.

Set your logo and company name in **Settings → Reports**.

### Certificates

One page per pickup, for its box: the serial number, QR code, frequency response and key figures, with your sign-off line. **Include construction details** adds the magnet, wire and turns. The paper size comes from **Settings → Reports**.

## Hide, archive and delete

| Action | Where | Effect |
| --- | --- | --- |
| **Hide** | Right-click a library card, the pickup page menu, Bulk Edit (**Move…** or right-click, several at once), Device Files | Removed from the library, Compare, Explore tools and reports. Kept on disk. |
| **Archive** | Same places | Same as hide, but listed separately, for pickups you've sold or retired |
| **Back to library** (unhide / unarchive) | **Hidden & Archived** page, or the pickup page's status button | Brings the pickup back |
| **Delete from library** | **Hidden & Archived** page only | Permanently removes the pickup and its captures from the library |

[Sample pickups](#sample-pickups) can only be archived and brought back: never hidden, edited or deleted.

Click a column title on the **Hidden & Archived** page to sort by it.

A later sync never brings back a hidden, archived or deleted pickup.

**Delete from library** is only available for pickups that are already hidden or archived, so nothing is deleted from the main library by accident. Before deleting:

- a confirmation sheet lists exactly what will be removed
- a backup of the database is taken, so **Settings → Maintenance → Restore** can undo it
- your raw `.txt` backups are kept unless you tick **Also move the raw backup files to the Trash**

Importing a raw file by hand (**Settings → Maintenance → Import**) restores a deleted capture. Nothing on the analyser is touched.

## Backup files

**File → Export Backup…** (⇧⌘B; Ctrl+Shift+B on Windows), or **Settings → Maintenance → Export backup…**, saves your whole library as one file named with the date and time, for example `PickupLab-Backup-2026-12-02_1530.zip`. It goes in the backups folder unless you choose somewhere else. It holds:

- the library database (captures, pickups, sync log, pending updates)
- your dropdown lists, logo and background
- your batches and their results
- the records of reports you've made
- every raw capture file

Use it to keep a copy off this computer, or to move your library to another Mac or PC.

**File → Import Backup…** compares a backup with your library and shows what would change before anything happens:

![Import backup review](images/import-backup.png)

- **New pickups and captures** in the backup are added, with their raw files.
- **Conflicts:** pickups edited differently in the two places are listed side by side, field by field. Choose **Keep mine** or **Use backup** for each, or use **Set all**. The default is **Newest wins**. Measured values come from the raw files, so they can't conflict; only your own details (maker, notes, construction and so on) can.
- **Deleted here:** captures you deleted from this library stay deleted unless you tick **Restore**.
- **Only in your library:** always kept. Importing never removes anything.
- **Batches** only in the backup are added. If both have the same batch, the copy with more measurements is kept.
- New dropdown values and report records are added; your logo and background are only copied if you don't have one.

A snapshot is taken before importing, so **Settings → Maintenance → Restore** can undo it. Importing the same backup twice finds nothing to do.

## Explore tools

Pickups measured in a [batch](#batch-measurement) are left out of these pages. Tick **Include batch pickups** on the Tone Map, Find Similar, Sound Target or Pickup Pairing to use them as well; the setting is shared with the Library.

### Tone Map

![Tone Map](images/tonemap.png)

Plot output, any measurement or a Tone DNA axis against any measurement, for example output against loaded resonance. **Output** is the default X axis. It's estimated from inductance (output voltage follows the turns, and inductance follows turns squared, so √L tracks output) and shown as a percentage of your library's median pickup. It doesn't include magnet strength, so a ceramic pickup is louder than its output figure suggests, and covers or steel cores shift it a little. Points are coloured by a field of your choice. Triangles are in-guitar captures. Click a point to open the pickup.

### Find Similar

![Find Similar](images/similar.png)

Pick a pickup and see the others ranked by similarity, as a percentage (100% = identical). The score combines:

- the difference in curve **shape** from 100 Hz to 10 kHz (RMS dB, with level offsets removed)
- the distance between key measurements
- the Tone DNA distance, when both have it

Each result shows its score as a ring, which is fainter for weaker matches, and the curve difference in dB RMS and the measurement distance. Click a result, or move through the list with the arrow keys, to see it in the pane on the right. The selected result's ring gets a bright outline. The pane shows:

- the three parts of the score
- both frequency responses, the reference dashed and the match in gold
- both Tone DNA profiles on one radar (a dashed match profile means its DNA is estimated)

**Open** goes to the match's pickup page. **Compare** opens the two pickups in Compare.

### Sound Target

![Sound Target](images/soundtarget.png)

Describe the sound you want and get the library ranked by how close each pickup is. There are three ways to set the target:

- drag a handle on the radar in or out along its axis
- use the five sliders (brightness, clarity, compression, attack, body)
- **Start from** an existing pickup

The radar, sliders and list all update as you go. **Reset** puts every axis back to 50.

Click a result, or hover over it, to draw its Tone DNA (teal) over your target (dashed gold) on the radar.

### Load Simulator

![Load Simulator](images/loadsim.png)

Models each pickup in a guitar circuit using its measured R, L and C, so pickups captured under different loads can be compared fairly. Change the cable, pots, tone cap, amp input, knob positions and treble bleed. See [Load Simulator](load-simulator.md) for the full model.

### Pickup Pairing

![Pickup Pairing](images/pairing.png)

Suggests sets of pickups that go well together, with a score, the output ratios and notes on why they match (balanced output, complementary tone). Choose **Two pickups** for neck / bridge pairs, or **Three pickups** for neck / middle / bridge sets, for guitars such as a Stratocaster. Pickups need their **Position** set (Neck, Middle or Bridge); it's inferred from names like _NECK, _MID and _BRIDGE.

- **Two pickups:** a neck about 0.88 × the bridge's output (estimated from inductance) counts as balanced.
- **Three pickups:** the output should step down evenly from bridge to neck: the middle about 0.94 × the bridge, the neck about 0.88 × the bridge. Brightness should rise, and body fall, from neck to middle to bridge, and all three should have similar compression. **Output N / M** shows the neck's and middle's output as a ratio of the bridge's.
- **Compare** opens the pair or set on the Compare page.

## Device pages

### Direct Control

![Direct Control](images/directcontrol.png)

Starts a measurement on the Tonefinder from your computer and brings the result straight into your library. It needs [Tonefinder software TF_43 (Direct Control 3.0.2) or later](device-and-sync.md#tonefinder-software).

This page and Batch Measurement are greyed out until Pickup Lab has reached your Tonefinder and checked its software.

1. Press **Check Tonefinder**.
2. Choose **Pickup** (full test, on the bench) or **Guitar** (guitar test, with the pickup installed).
3. Type a name: 1 to 20 letters, numbers, underscores or hyphens. It must be new, because the Tonefinder never overwrites a file.
4. Connect the pickup or guitar, place the exciter, and press **Start measurement**.

The Tonefinder **turns its Wi-Fi off while it measures**, so the page can only wait. When the Tonefinder is back, Pickup Lab downloads the capture, checks that its curves are complete and saves it. Syncing waits until then. **To stop a measurement, use the Tonefinder's touchscreen.**

If the result doesn't arrive, press **Check Tonefinder** again later. A start is only ever sent once, so nothing is measured twice. You can close Pickup Lab meanwhile: the result stays on the Tonefinder.

### Batch Measurement

Measures a run of the same pickup and checks each one against a **reference** (the batch's master). It also needs [Tonefinder software TF_43 (Direct Control 3.0.2) or later](device-and-sync.md#tonefinder-software).

**Set up the batch**

- **Reference pickup:** a pickup with a bench measurement. The tolerances are the ones on the [Quality Control](#quality-control) page, and the batch keeps the ones it starts with.
- **Names:** `STRAT_`, first number 9 and 8 pickups make `STRAT_009` to `STRAT_016`. The number carries on from the last one you used. Pickup Lab checks that no name is already on the Tonefinder or in your library, and that the Tonefinder has room (it holds 100 files).
- **Details for every pickup:** type, position, magnet, wire and turns, written to each pickup. **Copy from reference** fills them in; **Save as template** keeps them for next time.

**Measure**

1. Place a pickup and the exciter, then press **Measure** or the space bar.
2. Keep both still until the result appears. You see **PASS**, **FAIL** or **INCOMPLETE**, the reasons, and where each value sits within its tolerance.
3. Press the space bar for the next pickup. Or press **Measure again** to repeat it under a new name (`STRAT_009_R2`). **The last measurement counts.**

You start every measurement yourself, so there's time to change the pickup. The numbered squares show the results so far; click one to look at it again. If you close Pickup Lab, the batch opens where you left it. **End batch** goes to the summary, and **Continue batch** there carries on later.

**Listen for the result.** A sound plays when each measurement ends, so you needn't watch the screen:

| Sound | Meaning |
| --- | --- |
| Two rising notes | PASS |
| Two falling notes | FAIL, or INCOMPLETE because values are missing |
| Three low notes | No result. Look at the screen |

Direct Control plays one note when the result is saved, or the three low notes. Turn the sounds off in Settings, under **Measuring**.

The library is backed up once, before the batch's first result.

**Previous batches** lists every batch you've measured. **Open** shows its summary, and **PDF report** opens its report. **Clean up…** [deletes batches you no longer need](#clean-up-batches).

### Batch summary

![Batch summary](images/batch.png)

- The totals, and which parameters were outside tolerance most often.
- **Master** lists the values and tolerances the batch started with, the batch's average, and how many pickups are outside each tolerance. Later changes to the master don't change the results.
- **Pickups** lists every pickup with its result, and why it didn't pass. A pickup that was measured more than once shows each measurement, and **the latest one counts**. Use the buttons above the list to see only the failures, for example. Click a pickup to open its page.
- **Spread of readings**, at the bottom, has a row for each reading and a dot for each pickup. The shaded band is the tolerance, with the master in the middle and the batch's average in gold. Dots close together mean the pickups match each other; a group away from the middle means the whole batch differs from the master. Every row uses the same scale, in tolerances, so a tighter tolerance spreads the dots out more. Point at a dot for its pickup and value. A value more than eight tolerances away sits at the edge.
- **Export PDF report** makes one PDF for the whole batch: every pickup's result, then all checked values with their average and spread. Spread is the relative standard deviation, for all the pickups and for only those that passed.
- **Report for each pickup…** makes [a separate PDF for each one](#one-report-for-each-pickup-in-a-batch).
- **Labels for PASS** opens [Labels](#labels-and-certificates) with the pickups that passed.

Deleting a pickup from the library keeps its result in the batch. Batches are kept in your data folder and included in [backup files](#backup-files).

### Clean up batches

Trial runs and finished batches fill up the Tonefinder and your library. Press **Clean up…** on a batch's summary, or beside **Previous batches** to do several at once. Choose what goes:

- **On the Tonefinder:** delete the batches' files, retests included. Only files with a verified copy in your library are deleted, and this can't be undone on the Tonefinder.
- **In your library:**
  - **Leave everything** (default) makes room on the Tonefinder only.
  - **Delete the pickups, keep the results** removes them from the library. The batch's summary and its PDF report still work, but reports and labels for single pickups need the pickups.
  - **Delete the pickups and the results** removes the batch as well. Its folder goes to the Trash (the Recycle Bin on Windows).
- **Also move the raw backup files to the Trash** removes the capture files from the data folder too.

Every name is listed before you confirm. The master always stays, and so does any pickup that has other measurements or is the master of another batch. Your library is backed up first, so you can undo the library's part from **Settings → Maintenance → Restore**.

The Tonefinder's files are deleted first. If any can't be, nothing in your library is changed and you can try again. Do both together when you want both: a file left on the Tonefinder can't be deleted from Pickup Lab once its pickup is gone.

### Updates

![Updates](images/updates.png)

Changed copies of captures already in your library, found by a sync or by the daily full check. Each one shows the values that changed (*in your library → on the device*) and whether the measured curve changed. **Accept update** adds it as a new version of the same pickup and keeps your details; **Ignore** leaves the library unchanged. When one arrives you're asked "Data change detected on NAME. Accept update?", unless you have unsaved Bulk Edit changes, in which case it waits. **Full check now** downloads every file and compares checksums. See [Device and sync](device-and-sync.md#changed-files).

### Device Files

![Device Files](images/devicefiles.png)

Lists the files currently on the analyser, with their size, whether a verified local backup exists, and which pickup record they belong to. Click a column title to sort. Select files to hide or archive their records, or delete them from the device. See [Device and sync](device-and-sync.md#deleting-files-from-the-analyser).

### Sync Log

One row per sync that found something (new files, changes, deletions or errors), with how many files were listed and downloaded. Checks that find nothing new, or find the device switched off, are not logged, so the list stays useful.

## Captures, pickups and in-guitar tests

- A **capture** is one `.txt` measurement file from the analyser.
- A **pickup** is the physical pickup. It can have several captures: bench (unloaded and loaded), in-guitar and re-measurements.
- **In-guitar** captures are measured with the pickup installed. A capture counts as in-guitar if its name starts with `G_` or `G-`, or if the analyser marks it as a guitar test. Both rules can be changed in **Settings → Captures**. In-guitar captures only have a loaded curve, and are always treated as loaded.

## Tone DNA

Tone DNA is the analyser's 0–100 rating of **brightness, clarity, compression, attack and body**. The analyser sometimes leaves these blank. When it does, Pickup Lab estimates them from the measured response:

- If enough captures in your library have analyser ratings, Pickup Lab fits a model to them and uses that (typically within ±5–9 points).
- Otherwise it uses a fixed formula based on resonance, peak, inductance, resistance, Q and low-mid energy, each compared with the built-in sample pickups. The samples are the same for everyone, so these estimates don't change when you hide, archive or add pickups, or hide the samples.

The radars are laid out as on the Tonefinder's screen: Brightness points right, then Clarity, Compression, Attack and Body follow clockwise. Small radars use three-letter names; hover over a library card's radar to see all five values.

Tone DNA is the Tonefinder's own rating scale, so Pickup Lab is careful to show where every rating came from:

- Estimated ratings are always drawn **dashed** and marked **est. DNA**. Hover over the badge for an explanation.
- The pickup page says "Rated by the Tonefinder" or "Estimated by Pickup Lab" under the radar, and shows a **Tonefinder** badge when the analyser supplied the ratings.
- On Compare, and in PDF reports, a note explains that dashed radars are Pickup Lab estimates and not Tonefinder ratings. The report glossary says the same.

Estimates never replace ratings from the analyser.
