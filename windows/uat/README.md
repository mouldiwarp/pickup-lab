# Windows user acceptance testing

Results of hands-on testing of the Windows app (preview) on a real PC, by a tester new to Pickup Lab and the
Tonefinder. The test plan was kept as a spreadsheet. Each round is exported here as CSV, one row per test: ID, area,
priority, steps, expected result, result, severity and the tester's notes. Library-specific names in the notes are
replaced with placeholders.

## Round 1: December 2026

- **Build:** the `windows-gaps` branch, from CI runs 49100970970 and 49104635744 (x64), with a scratch library made
  from the sample backup and capture files.
- **Screen:** a laptop at 100%, 125%, 150% and 175% display scaling.
- **Results:** [2026-12-uat-results.csv](2026-12-uat-results.csv): 63 tests, **54 pass, 8 fail, 1 not run** (HA-02).

| Test | Severity | Found | What changed |
| --- | --- | --- | --- |
| BE-01 | Major | Bulk Edit's Status drop-down had no choices | The Status column uses a themed drop-down that opens straight away. |
| BE-02 | Minor | Bulk Edit column order not always kept | Saving the layout keeps the construction columns that hadn't loaded yet. Recheck on the PC. |
| HA-01 | Minor | Hidden & Archived rows white until selected; "Archive…" unclear | The rows use the dark theme and open on double-click. The pickup page button is now **Hide or archive…** (both apps). |
| WG-04 | Minor | No obvious way to unarchive | Archived pickups offer **Unarchive (back to library)**. The Hidden & Archived button is now **Back to library** (both apps). |
| PK-04 | Minor | A drop-down override couldn't be cleared | Changed fields have a ↩ clear button (both apps). Picking the first "Device: …" entry still works. |
| LI-02 | Minor | Search still found a renamed pickup by its old name | By design: search includes capture file names, which keep the name the pickup was captured under. The user guide now says so. |
| IN-04 | Cosmetic | Tone Map labels ran together | Labels that would overlap are left out; hover a point to see its name (both apps). Recheck at 125–175% scaling. |
| CO-01 | Cosmetic | Compare ↑ ↓ markers hard to see | Larger, bolder and brighter (both apps). They still don't use colour, because gold and teal are the pickups' own colours. |

Comments on tests that passed:

| Test | Comment | What changed |
| --- | --- | --- |
| EX-04 | Tone cap stops at 100 nF; wants common values | The tone cap is now entered in µF with a **Common** list, up to 0.47 µF (both apps). |
| DV-06 | Show the date and time of the last sync | The status panel always shows it now, also after a sync in the same session (both apps). |
| HE-07 | Report a Problem mentions only macOS | Troubleshooting asks for the platform and version, and the docs give the Windows paths, shortcuts and differences throughout. |
| WG-03 | "Unmerge" might be clearer than "Split off" | The name stays the same; its tooltip now says it unmerges a capture. |

Next round: retest the eight failures and the four comments, and run HA-02.
