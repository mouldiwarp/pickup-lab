# Roadmap

What's planned after 0.3.0, roughly in order. Each item ships in both apps in the same release, with docs, tooltips,
in-app help, PARITY.md and the changelog updated (see CLAUDE.md), and is tested on a Mac and a Windows PC before
release.

## Status (branch `roadmap-0.4`, not released)

| Item | State |
| --- | --- |
| 1. Find Similar ring highlight | Built in both apps. Mac checked; Windows builds, to check on a PC. |
| 2. Sound Target live radar | Built in both apps. Mac checked; Windows builds, to check on a PC. |
| 3. Documentation screenshots | Script ready (`tools/demo/screenshots.sh`); the images still need retaking on a Mac with Screen Recording allowed. |
| 4. Save to Tonefinder | Not started: waiting on the Tonefinder team. |
| 5. Windows signing | Step 1 done (QuestPDF replaced with SkiaSharp). Steps 2 and 3 need the SignPath application. |

## 1. Find Similar: ring highlight (0.4)

Idea from the Tonefinder team's Windows version. Their 0.2.9 build was checked
([notes](notes/tonefinder-windows-0.2.9.md)): its ring is only a score ring (gold arc with `82%` in the middle, tooltip
"82% match"). It has no selection, highlight or detail pane, so everything below goes further than theirs. Both our
apps already have the ring. For an easy first step, show `%` in the centre and give screen readers "82 percent match".

**Today:** Find Similar lists the 12 closest pickups. Each row has a score ring (a gold arc showing 0–100), a line of
distances and a small chart of its curve over the reference.

**Planned:**
- **Highlight the selected match.** Clicking a row (or moving with ↑ ↓) selects it. Its ring gets a bright outline and
  a slightly larger size, and the row is tinted, so it's obvious which match you're looking at.
- **Detail pane for the selected match.** A full-size frequency response chart with the reference dashed and the match
  solid (zoomable, with peak labels), both Tone DNA radars overlaid, and the score split into its three parts: curve
  shape, measurements and Tone DNA. **Compare** and **Open** buttons sit there instead of on every row.
- **Rings show how strong a match is at a glance.** Keep gold for the arc (gold and teal are the pickups' own colours,
  so no traffic-light colours). Use the arc's opacity or thickness for score bands, and a tooltip with the score's
  meaning.
- The best match is selected when the page opens.

**Work:**
- Mac: `SimilarView` and `ScoreRing` in `Sources/PickupLab/Views/ExploreViews.swift`. Windows: `SimilarView.xaml`,
  `SimilarViewModel.cs` and the `ScoreRing` control.
- The three parts are already in each `Similarity.findSimilar` result (curve RMS, metrics distance, DNA distance) and
  pinned by the similarity golden file, so this is display work only.
- New tooltips in `shared/help-source/tooltips/`, then run HelpGen.
- Docs: the Find Similar section of `docs/user-guide.md`, and a new `docs/images/similar.png`.

## 2. Sound Target: radar that updates live (0.4)

Idea from the Tonefinder team's Windows version. Their 0.2.9 build was checked
([notes](notes/tonefinder-windows-0.2.9.md)). Their "live radar" is the target radar redrawn on every slider move,
while the whole ranked list is rebuilt each time (no debounce or easing). Their radar can't be dragged and draws no
match over the target. Each list row has a small radar, the five values and `Δ distance`. Our apps already match the
live part, so the plan below goes further than theirs. Check that our rows show the small radar and the five values.

**Today:** five sliders set the target Tone DNA. The large radar shows only the target, and the list re-ranks as the
sliders move.

**Planned:**
- **Drag the radar itself.** Each axis has a handle. Dragging it along its axis sets that value, and the slider follows
  (and the reverse).
- **Overlay the selected match.** Selecting or hovering a row in the list draws that pickup's DNA on the large radar
  (target dashed, match solid), so you see where it differs while you adjust. The list re-ranks as you drag.
- **Smooth updates.** Ease the radar between values. While dragging, re-rank at most a few times a second if a large
  library makes it slow.
- **Reset** and **Start from a pickup** stay as they are.

**Work:**
- Mac: `SoundTargetView` and `DnaRadar` (`ExploreViews.swift` and the charts folder). Windows: `SoundTargetView.xaml`,
  `SoundTargetViewModel.cs` and the `DnaRadar` control.
- Put the maths for turning a pointer position into an axis value (projection onto the axis, clamped 0–100) in both
  cores (`PickupLabCore` and `PickupLab.Core`), with a golden file so drag behaviour matches.
- Tooltips, user guide section and a new `docs/images/soundtarget.png`.

## 3. Refresh documentation screenshots

The images in `docs/images/` date from before 0.3.0, so the charts don't show 20 kHz or peak labels. Retake them from a
sample library (never the owner's), after items 1 and 2 so `similar.png` and `soundtarget.png` are only taken once.

`tools/demo/screenshots.sh` does this: it makes twelve made-up pickups, serves them from a stand-in analyser on
127.0.0.1, syncs them into a scratch library with its own copy of the app, and captures each section's window at
1440×900. Run it on a Mac with Screen Recording allowed for the terminal, then check the images and commit them.
`import-backup.png` and `updates.png` need hand-made state and aren't covered.

## 4. Save to Tonefinder (waiting on the Tonefinder team)

Writing files back to the analyser. On hold until the team confirms how the device handles uploads:

- the endpoint and the format it expects
- what happens when a file name already exists
- size and character limits
- whether an upload can affect captures already stored

Their 0.2.9 build already has Save to Tonefinder. The [notes](notes/tonefinder-windows-0.2.9.md) record the request
(multipart `POST /upload` with the same filename), the 14 device fields it edits, and its safety steps: check the hash,
write a backup folder, confirm, check the hash again, upload, then read back and compare byte for byte. Copy those
steps. But it was tested only against a local test server, so the questions above still need the team's answers.

Until then Pickup Lab only reads from the device, apart from deleting files that have a verified backup.

## 5. Windows code signing

The free SignPath Foundation route, as the final Windows step.

1. ~~Replace QuestPDF in `windows/src/PickupLab.Reports`.~~ Done. QuestPDF isn't OSI-licensed, which would have blocked
   the SignPath application. The plan said PDFsharp/MigraDoc, but the report is now drawn with SkiaSharp (MIT) instead:
   the app already ships it for charts, it writes PDFs, and the same drawing makes the preview images, which PDFsharp
   can't. `Layout.cs` is a small layout kit (text, rows, tables, pictures, page breaks). Same pages, sizes and wording;
   checked against the QuestPDF output page by page. To check on a PC: Segoe UI and Georgia in the PDF, and the preview.
2. Apply to SignPath Foundation, then add signing to `.github/workflows/release.yml`.
3. Remove the SmartScreen "Run anyway" step from `docs/windows.md`.
