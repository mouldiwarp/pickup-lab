# Sample library

The built-in sample pickups: the Tonefinder reference library (rev 0), 54 of the 59 capture files supplied by the
Tonefinder's makers, kept in `files/` as supplied except for the corrections and removals listed below (`.gitattributes` stops
Git changing their line endings).

`library.json` lists each file with its sample id (`sample:<slug>`), the pickup name shown and its group (also
added as a tag). After changing anything here, run `dotnet run --project tools/HelpGen`: it regenerates
`Sources/PickupLabCore/Generated/SampleLibraryData.swift` and `windows/src/PickupLab.Core/Generated/SampleLibraryData.cs`,
which embed the files in both apps. Then rewrite the golden file with
`PICKUPLAB_WRITE_GOLDEN=1 swift test --filter GoldenTests` (`shared/golden/samples.json`; the Windows tests check it).

Both apps merge the samples into the library in memory (`SampleLibrary.merged`); nothing about them is written to
the data folder except `db/samples.json`, the ids of archived samples. A user capture with the same contents
(same capture id) replaces its sample.

## Corrections made here

Agreed with the owner, pending the next revision from the Tonefinder team:

- `36_BURSTBUCKER_BRIDGE`: `InductancefromScan` 5097 changed to 5.097 (a missing decimal point; every other file
  gives henries).
- `59_P90_LINDYFRALIN_BRIDGE`: `LoadedResonantFreq` 2.15 changed to 2150 (kHz written in a Hz field; the file's
  own calculated value is 2253 Hz).
- Files 46–50 (Burns Trisonic neck, middle and bridge; Charlie Christian T-style and H-style) left out: they have
  "Pending" and "n.a." in place of the measurements and all-zero curves, so they showed flat curves with no
  resonance. Add them back from the Tonefinder team's next revision once it has real data. The sample ids they
  had (`sample:burns-trisonic-*`, `sample:charlie-cristian-*`) may still be listed in a user's `db/samples.json`
  as archived; the apps ignore ids with no sample.

## Known quirks in the source data (rev 0)

Raised with the Tonefinder team; kept as supplied until they reply.

- The Strat 50s set holds the same measurements for neck, middle and bridge; in the 60s and 70s sets neck and
  bridge are the same and the middle differs only in polarity.
- Fill factor is a fraction in some files (0.6) and a percentage in others (45); turns are sometimes per coil
  ("5500 x 2 COILS"); spelling varies ("SINGLE", "Single", "single"), so the filters list each spelling.

Not a problem, handled by the apps:

- Every file is dated 01/01/2026 at 0:00 (a timestamp reset), which the apps
  don't read as a measurement date; samples show 1 Jan 2026 as their date added.
- Text in data fields is ignored: "n.a.", "Pending" and the like read as no value, a numeric construction field with
  no number in it (a fill factor of "by hand") as not set, and the integrity column's source notes ("Info from
  www") aren't analyser checks, so they're left out. Comments are kept as they are.
- `heightCoil` is in micrometres (12700 = 12.7 mm).
