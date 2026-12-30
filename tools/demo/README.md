# Demo data for screenshots

Made-up pickups for documentation screenshots, so they never show anyone's own library, paths or network.

- `gen.py <folder>` writes twelve capture files in the Tonefinder's format (synthetic curves from an RLC model).
  With `--batch` it writes a batch of twelve alike instead.
- `batch.py <library>` makes a finished batch of those, once they are synced.
- `fakedevice.py <folder> <port>` serves them the way the analyser does (`/serverFiles` and the files). Read-only.
  With `--direct` it also answers Direct Control and "measures", saving new files in the folder, so use a copy. Words in
  the name try out problems (FAIL, LOST, DRIFT…): see the top of the file.
- `win.swift` lists a process's windows, so a window can be captured by process id.
- `screenshots.sh [section ...]` puts it together and retakes `docs/images/*.png` at 1440×900.

The script runs its own copy of the app with a separate bundle id and a scratch library (`PICKUPLAB_CONFIG`), so
it doesn't touch your library, settings or running copy. It needs Screen Recording permission for the terminal and
an unlocked screen.
