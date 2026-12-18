# Sample library

The built-in sample pickups: the Tonefinder reference library (rev 0), 59 capture files supplied by the
Tonefinder's makers, kept byte for byte in `files/` (`.gitattributes` stops Git changing their line endings).

`library.json` lists each file with its sample id (`sample:<slug>`), the pickup name shown and its group (also
added as a tag). After changing anything here, run `dotnet run --project tools/HelpGen`: it regenerates
`Sources/PickupLabCore/Generated/SampleLibraryData.swift` and `windows/src/PickupLab.Core/Generated/SampleLibraryData.cs`,
which embed the files in both apps. Then rewrite the golden file with
`PICKUPLAB_WRITE_GOLDEN=1 swift test --filter GoldenTests` (`shared/golden/samples.json`; the Windows tests check it).

Both apps merge the samples into the library in memory (`SampleLibrary.merged`); nothing about them is written to
the data folder except `db/samples.json`, the ids of archived samples. A user capture with the same contents
(same capture id) replaces its sample.

## Known quirks in the source data (rev 0)

Kept as supplied; worth raising with the Tonefinder team for the next revision.

- `36_BURSTBUCKER_BRIDGE`: inductance 5097 H (probably 5.097 H). It's an outlier on the Tone Map's Output axis
  while the library holds only samples.
- The Strat 50s, 60s and 70s sets each repeat identical values across their pickups.
- Files 46–50 (Burns Trisonic, Charlie Christian) have "Pending" and "n.a." in place of most measurements and
  all-zero curves, so they show flat curves, no resonance and no turns.
- Every file is dated 01/01/2026 at 0:00, so the dates say nothing about when the pickup was measured.
- The integrity column holds "Info from www" (and the comments "Info from www.echoesofmars.com"), so integrity
  flags are left out.
- Some `heightCoil` values are implausible (e.g. 12385); "Cristian" is spelled as in the files; some file names end
  in `.TXT`.
