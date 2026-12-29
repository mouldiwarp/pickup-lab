# Changes from Tonefinder's 3.0.8, for Felix to review

A running list of where the shared app differs from the Windows 3.0.8 build that Tonefinder sent us. Add a line here
whenever we do something differently. Last updated 2026-12-29.

**Status:** *Built* is in both the Mac app and the shared Windows app, on a branch that isn't released.
*Planned* is agreed on our side and not built.

## Kept as Tonefinder made it

| What | Status |
| --- | --- |
| Tone DNA axes: Brightness to the right, then clockwise; dashed axes, three-letter names on small radars, values on hover | Built |
| Repeat captures saved in `versions/2/`, `versions/3/`… | Built |
| No library backup when a sync adds nothing | Built |
| A device file whose real name ends like `__1a2b3c4d` isn't renamed | Built |
| Direct Control and Batch Measurement, with the same three commands and the same flow | Built |
| Labels and Certificates | Built |
| One PDF report for a whole batch | Built |
| Closing the app during a measurement warns first, and the batch can fetch the result later | Built |

## Changed or added

| # | In 3.0.8 | In the shared app | Why | Status |
| --- | --- | --- | --- | --- |
| 1 | The next repeat number looks only in `versions/` | It also counts `NAME (2).txt` files from 2.0.0 | A library used with 2.0.0 keeps one clear order | Built |
| 2 | Rebuilding from raw files sorts by path, so version 10 comes before version 2 | Sorts by day, name, then number | Versions could be numbered in the wrong order. The fault was already in our 2.0.0 | Built |
| 3 | Radar size and position | Both apps work out the largest radar that fits its names, so some may differ slightly in size | The two apps draw text differently, and this keeps them alike | Built |
| 4 | Version 3.0.8 | The shared release is 3.1.0 | Two different apps must not have the same number | Planned |
| 5 | Batch history is kept beside the settings, on one PC | Each batch is a folder in the library, with a copy of the master's measurement | It's then in backups, and opens on Mac and PC. Existing 3.0.x batches are copied in once | Built |
| 6 | A batch opens from the history on the Batch page | The same place, with a summary page for each batch: its master, every pickup, retests and results, and a chart of how the readings are spread. Batch pickups are left out of the Library unless you include them or search | Go back to one pickup without the Library filling up | Built |
| 7 | Batch pickups appear on every page | They are left out of the Explore pages (such as Find Similar and Tone Map) unless you include them | 50 nearly identical pickups would hide everything else | Built |
| 8 | Not in 3.0.8 | An optional order reference on each pickup, and a shipping report for one buyer's set | A set can come from several batches and days. Each pickup is checked against its own master | Planned |
| 9 | Reports save the customer's name (as in 2.0.0) | The name is printed but no longer saved | Less personal data in libraries and backups | Planned |
| 10 | A retest can be named past the device's 20 characters (`_R10` on a long name) | The name is checked before the job starts | The start would fail. Found by reading the program, not by testing | Built |
| 11 | `batch.json` keys start with a capital (`StartedAt`), and it holds job details such as the pending measurement | Keys start in lower case (`startedAt`), like our other files, and there is one new key, `referenceCaptureId`. Job details stay beside the settings. The old keys can still be read | One style in the data folder. Nothing about a running job ends up in backups | Built |
| 12 | Library snapshots and backup files leave batches out | Snapshots and backup files also carry batches. If two copies of a batch differ, the one with more measurements is kept | Batches can be restored like everything else | Built |
| 13 | Every pickup is in one long drop-down list (as in 2.0.0) | A list with a search box, and groups for your pickups, each batch and the samples | A few batches made the list too long to use | Built |
| 14 | A report covers up to 10 pickups in one PDF (as in 2.0.0) | As well as that, a batch can be saved as one PDF per pickup, each with its result against the batch's master | Each pickup can be sent out with its own report | Built |
| 15 | Reports and Labels are in the "Pickups" group of the sidebar | They have a group of their own, "Paperwork" | Paperwork is separate from measuring and data | Built |
| 16 | Five A4 label sizes, named by their measurements | More sizes, for A4 and US Letter paper, named by their Avery numbers | Easier to match to the box in the shop, and usable in the US. Start position, copies, printer adjustment and outlines work as in 3.0.8 | Built |
| 17 | No sound when a measurement ends | A sound for pass, fail, done and no result, which can be turned off in Settings | You can work at the bench without watching the screen | Built |
| 18 | A batch's files and pickups are deleted one page at a time | **Clean up…** deletes a batch's files from the Tonefinder, its pickups from the library, or both, for one batch or several. It uses the same delete command and checks as Device Files | Trial runs fill up the Tonefinder's 100 places and the library | Built |
| 19 | (New since 2.0.0; not compared with 3.0.8) | Tonewinder's logo in the sidebar and in a new About window, which also names the collaboration and links to tonewinder.es | To show that the app is a collaboration | Built |
| 20 | The Tonefinder's software isn't checked | Pickup Lab asks for the software version first on every connection. Direct Control and Batch Measurement stay greyed out until it is TF_43 (Direct Control 3.0.2) or later, the version is shown in the sidebar, and a message gives the download and the steps to update | Customers find out why something isn't available, and how to fix it | Built |
| 21 | New Tonefinder software is installed by hand, on its own web page | **Update device** in that message downloads the software, checks it against a checksum built into Pickup Lab, sends it to the same update page and waits for the restart. It is sent once, only after the user confirms. The manual steps are still shown | Easier, and the wrong file can't be installed | Built. Worked on a real Tonefinder from 3.0.1 (Mac) and from TF_42 (Windows) |

## Questions for Felix

1. Do you agree with changes 1 to 21? Which would cause problems for your customers?
2. *(Answered: yes)* Are you happy for the Direct Control commands to be visible in the public source code?
3. Pickup Lab now links to TF_43 (Direct Control 3.0.2) on our GitHub page, where anyone can download it. Is that all right for all customers, and will it become the standard version? *(Answered: 3.0.2 has no separate touchscreen file.)*
