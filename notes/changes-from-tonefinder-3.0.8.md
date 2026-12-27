# Changes from Tonefinder's 3.0.8, for Felix to review

A running list of where the shared app differs from the Windows 3.0.8 build that Tonefinder sent us. Add a line here
whenever we do something differently. Last updated 2026-12-27.

**Status:** *Built* is in the Mac app on a branch. *Planned* is agreed on our side and not built. Nothing here has
changed the Windows app yet.

## Kept as Tonefinder made it

| What | Status |
| --- | --- |
| Tone DNA axes: Brightness to the right, then clockwise; dashed axes, three-letter names on small radars, values on hover | Built |
| Repeat captures saved in `versions/2/`, `versions/3/`… | Built |
| No library backup when a sync adds nothing | Built |
| A device file whose real name ends like `__1a2b3c4d` isn't renamed | Built |
| Direct Control, Batch Measurement, Labels and Certificates | Planned |

## Changed or added

| # | In 3.0.8 | In the shared app | Why | Status |
| --- | --- | --- | --- | --- |
| 1 | The next repeat number looks only in `versions/` | It also counts `NAME (2).txt` files from 2.0.0 | A library used with 2.0.0 keeps one clear order | Built |
| 2 | Rebuilding from raw files sorts by path, so version 10 comes before version 2 | Sorts by day, name, then number | Versions could be numbered in the wrong order. The fault was already in our 2.0.0 | Built |
| 3 | Radar size and position | The Mac works out the largest radar that fits its names, so some may differ slightly in size | The Mac draws text differently | Built |
| 4 | Version 3.0.8 | The shared release is 3.1.0 | Two different apps must not have the same number | Planned |
| 5 | Batch history is kept beside the settings, on one PC | Each batch is a folder in the library, with a copy of the master's measurement | It's then in backups, and opens on Mac and PC. Existing 3.0.x batches are copied in | Planned |
| 6 | Batch history is on the Batch page | Each batch is also one card in the Library, which opens its master, pickups and results | Easier to find, and to go back to one pickup | Planned |
| 7 | Batch pickups appear on every page | They are left out of the Explore pages (such as Find Similar and Tone Map) unless you include them | 50 nearly identical pickups would hide everything else | Planned |
| 8 | Not in 3.0.8 | An optional order reference on each pickup, and a shipping report for one buyer's set | A set can come from several batches and days. Each pickup is checked against its own master | Planned |
| 9 | Reports save the customer's name (as in 2.0.0) | The name is printed but no longer saved | Less personal data in libraries and backups | Planned |
| 10 | A retest can be named past the device's 20 characters (`_R10` on a long name) | The name is checked before the job starts | The start would fail. Found by reading the program, not by testing | Planned |

## Questions for Felix

1. Do you agree with changes 1 to 10? Which would cause problems for your customers?
2. Pickup Lab's source code is public. Are you happy for the Direct Control commands to be visible in it?
3. Can anyone on the same network start a measurement, or does the firmware check who is asking?
4. How will customers get the new firmware, and will it become the standard one?
