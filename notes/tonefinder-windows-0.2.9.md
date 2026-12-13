# Notes: the Tonefinder team's Windows app, 0.2.9

Written 2026-12-13 to plan ROADMAP.md items 1, 2 and 4. That app is now retired (develop only here), but it shows
what the team asked for and how they built it.

**How this was found:** static reading of the shipped `PickupLab.exe` with REA, plus its `README.txt` and
`EQUIVALENCE-STATUS.md`. Nothing was run. Type names, method calls and text strings are **observed**. Lines marked
*(inferred)* are conclusions from those, not seen running.

| | |
|---|---|
| Build | PickupLab 0.2.9.0, .NET Framework 4.8, AnyCPU, 331 KB, not signed |
| SHA-256 | `005f26ff65a5ae43c6cbadca086ae6a5ac583fb791c23560bb82535b0608657f` |
| MVID | `113c0226-16d1-46ba-ac30-62763061fdb8` |
| Origin | A port of this repo at commit 4c5b0e27 (MIT). The whole UI is built in code in one `Workbench` class (117 methods), with no XAML files |

## Summary

- **Find Similar's "ring" is only a score ring**, with the percentage in the middle. Nothing is selected or
  highlighted. Both our apps already have the ring.
- **Sound Target's "live radar" is the slider-driven target radar.** Every slider move redraws the radar and rebuilds
  the ranked list. You can't drag the radar, and matches aren't drawn on it. Both our apps already do this.
- So ROADMAP items 1 and 2 (selection highlight, detail pane, draggable radar, overlay) **go beyond theirs**. They are
  our own ideas, not catching up.
- **Save to Tonefinder is fully built in theirs**, with careful checks, but per their own notes it was tested only
  against a local test server, never real firmware. It's a useful reference for item 4, not proof of how the device
  behaves.

## 1. Find Similar

Observed (`Workbench.SimilarPage`, `MatchRing`, `SimilarHit`):

- Controls: a reference pickup picker, an **Include in-guitar captures** toggle, and the caption "Combines response
  shape, electrical parameters and Tone DNA using the original algorithm."
- Calls `Similarity.Find(reference, candidates)`. Each `SimilarHit` has `Score` (int), `CurveRmsDb`,
  `MetricDistance` and `DnaDistance`, the same three parts as ours.
- Each result row is a 3-column grid:
  1. **`MatchRing`**: the score ring.
  2. The pickup name (semibold), then a line `Curve RMS … · DNA distance …`.
  3. **Open** (opens the pickup) and **Compare** (sets the compare set to the reference plus this match and goes to
     Compare).
- No small curve chart per row (`SimilarPage` never creates `MiniCurve`). Ours has one.
- No selection state, keyboard navigation or detail pane.

`MatchRing` (a WPF `FrameworkElement` that draws itself):

- One dependency property, `Score` (double; NaN draws nothing). Clamped to 0–100.
- Draws a full track circle (`#3B3B36`), then an `ArcTo` arc in gold `#C5A059` with round caps, starting at the top
  and running clockwise.
- Text in the centre: `"{score}%"`, Segoe UI semibold, drawn with `FormattedText`.
- Tooltip `"{n}% match"`. Screen-reader name `"{n} percent match"`.

**Compared with ours:** our `ScoreRing` (Mac `ExploreViews.swift`, Windows `Controls/DnaRadar.cs`) is the same idea:
a track, a gold arc from the top with round caps, and the number in the middle. Small differences: we show `82` and
not `82%`, and our tooltip explains the score (`Tips.similarScore`). If we want exact likeness, show the `%` and give
the screen reader "82 percent match".

## 2. Sound Target

Observed (`Workbench.TargetPage` and its closures `<>c__DisplayClass1ba` and `1c0`, plus `RadarChart`):

- Two columns:
  - **Left:** the heading "Describe the sound you want" and a large `RadarChart`. Under it, five sliders (Brightness,
    Clarity, Compression, Attack, Body), each with a value label, styled gold. They use `TickFrequency` with
    `IsSnapToTickEnabled`, so values snap to steps *(inferred: whole numbers)*. Then **Start from**, a pickup
    selector with the tooltip "Choose a pickup to copy its Tone DNA".
  - **Right:** the ranked list, with the footnote "Δ = Tone DNA distance. Lower is closer."
- **How the "live" update works:** each slider's `ValueChanged` handler updates its label and calls one refresh
  action. That action calls `InvalidateVisual()` on the big radar and **rebuilds the whole list**: it sorts every
  pickup by `Similarity.DnaDistance(target, pickup)` and takes the first N, every time. No debounce or easing.
- **Start from** copies the chosen pickup's five values into the sliders, which starts the same refresh.
- Each list row has:
  - a rank number
  - a compact `RadarChart` of that pickup's primary capture
  - the name
  - the values `Bri · Cla · Com · Att · Bod`, with "· est. DNA" when the values are estimated
  - `Δ {distance}`, with the tooltip "Tone DNA distance — lower is closer"
  - a button *(inferred: Open)*.
- Empty library: "Import captures to find pickups matching your target."
- A built-in self-check (used for their preview screenshots) has the messages "Target slider did not update radar."
  and "Start from did not copy Tone DNA." That matches their README's claim that the previews check the sliders
  update the radar.

`RadarChart`:

- Fields: `Captures` (list), `Compact` (bool), `Model` (`DnaModel`, for estimates) and `TargetValues` (double[]).
- Draws a grid and axes labelled Brightness, Clarity, Compression, Attack and Body. Each capture is drawn as a
  polygon, dashed with a see-through fill when its DNA is estimated (from `DnaModel.Fit`/`Effective`) and solid when
  it comes from the device. Legend: "Dashed: estimated · solid: device". Empty: "No DNA data".
- **Only `OnRender`, `Label` and the constructor exist, with no mouse or drag handlers**, so the radar is display
  only.

**Compared with ours:** `SoundTargetView` (Mac) and the Windows `SoundTargetView` already have the same layout,
"Describe the sound you want", five sliders, **Start from** (`matchFrom`), and live re-ranking with
`Similarity.rankByDna`. Their list rows show mini radars and the five values. Check ours do too before calling it
equal.

## 3. Save to Tonefinder (their 0.2.6+)

Observed (`Workbench.SaveToTonefinder` state machine `<SaveToTonefinder>d__1ca`, `DeviceClient`, `DeviceMetadata`):

**Where it is:** on the pickup detail page, a **Device file to update** picker and a **Save to Tonefinder** button.
The note beside them says: "Save to Tonefinder updates existing construction fields and Notes only. Name, filename,
Maker, Model, serial number, guitar, labels, position, base, bobbin and potting remain local."

**Steps, in order:**

1. Checks a file is selected and an address is set. If not: "Select the device file to update." / "Set the
   Tonefinder address in Settings first."
2. "Checking device file before upload…" Lists the device and finds the file. If it's missing: "The selected file is
   no longer on Tonefinder. Sync first."
3. Downloads it and compares its hash (`Parser.Hash`) with the local original. If they differ: "The device file has
   changed. Sync and review its latest version before saving."
4. `DeviceMetadata.Edit` makes the new file:
   - It edits lines in the `# DATA` section of the form `^key,value`, only for these keys: `pickupType`,
     `pickup_class`, `magnetType`, `magnetShape`, `wireAWG`, `turns`, `insulation`, `wireTension`, `windingMode`,
     `fillingFactor`, `heightCoil`, `cover`, `materialCoil`, `notes` / `comments`.
   - Each key must appear exactly once ("Device field missing or duplicated: …"), and values must be one line.
   - It parses the result again and checks the measurements are unchanged.
   - If nothing changed: "Details saved locally. No supported device fields changed."
5. Writes `device-write-backups/<yyyyMMdd-HHmmssfff>/`, holding the original, `requested.txt` and `operation.txt`.
   `operation.txt` records the file name, the original SHA-256 and the requested SHA-256.
6. A confirmation dialog: "Update this file on Tonefinder?", listing the fields, then "Measurements and filename will
   be retained." and the backup path.
7. Downloads the file **again** and compares hashes once more. If it changed: "The device file changed during review.
   Sync before retrying."
8. "Uploading metadata…" `POST /upload` (details below).
9. Downloads the file and compares it byte for byte with the requested file. If they differ: "Uploaded file did not
   match the requested bytes."
10. On success, imports the file as a new version, clears any pending change for it, logs it, and shows "Saved to
    Tonefinder and verified. Original backup: …". Any failure: "Upload outcome is unverified. Sync before retrying."
    There's no retry or rollback.

**The request they send:**

```
POST /upload HTTP/1.0
Host: <device>
User-Agent: PickupLabWindows/0.2
Content-Type: multipart/form-data; boundary=PickupLab<guid>
Content-Length: <n>
Connection: close

--PickupLab<guid>
Content-Disposition: form-data; name="file"; filename="<same filename>"
Content-Type: text/plain

<whole TXT file>
--PickupLab<guid>--
```

- *(inferred)* The boundary is `PickupLab` followed by a GUID formatted with `N`.
- Filenames containing quotes are refused.
- The upload overwrites the file by sending the same filename.

Their delete for comparison: `POST /delete`, form body `delete=<name>` (spaces sent as `+`).

They wrote their own small HTTP/1.0 client. It checks headers strictly: `200` only, rejects duplicate headers,
supports chunked transfer or Content-Length, and refuses responses that are too large.

**What this means for ROADMAP item 4:** it shows a careful design for us to copy (check the hash first, keep
backups, confirm, check again, upload, read back and verify). But **the endpoint and how it overwrites come from their
test server, not confirmed firmware behaviour.** The questions for the Tonefinder team in item 4 still need answers
before we ship it:

- Does `/upload` overwrite in place?
- Are there size or character limits?
- Does an upload touch other captures?
