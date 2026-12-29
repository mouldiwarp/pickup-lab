# Working on Pickup Lab with an AI assistant

This page is for anyone contributing with an AI coding tool (Claude Code, Codex, Cursor, Copilot, Gemini or similar).
The first part is for you. The rest is written for the assistant.

## For you

1. **Get a copy of the repo.** If you've been invited as a collaborator, clone it and push branches here. Otherwise
   fork it on GitHub and work in your fork. Pull requests work the same way from both.
2. **Install the tools** for the part you're changing:
   - Mac app: macOS 15 or later with Xcode 26 (Swift 6.2)
   - Windows app: the .NET 10 SDK. Its core tests also run on a Mac, but the app itself only runs on Windows.
   - Docs or tooltips: the .NET 10 SDK, on either system
3. **Start the assistant in the repo folder** with a message like this:

   > Read COLLABORATORS.md and CLAUDE.md in full and follow them. Then tell me your plan for this change before
   > editing anything: *(describe the change)*

   Say this even if your tool normally loads its own instructions file: not every tool reads these two.
   If it can't open files (a web chat, for example), attach or paste both.

   **With Claude Code** the instructions load by themselves, and these commands do the usual jobs:

   | Type | What it does |
   | --- | --- |
   | `/start-change` *(what you want)* | Gets the newest version, checks nobody is already doing it, plans it with you, then builds it on its own branch |
   | `/try-windows-app` | Opens your version with a separate test library |
   | `/share-change` | Runs the checks, sends the work to GitHub, opens the pull request and follows the results |

   They're plain instructions in `.claude/skills/`, so another assistant can read and follow the same files.
4. **Check the work before you open the pull request.** Read the diff, try the change in the app, and make sure you can
   explain it. You're responsible for what you submit, whichever tool wrote it.

Only @mouldiwarp can approve and merge into `main`, and only @mouldiwarp makes releases and previews. For a large
change, or one that alters the data folder format, open an issue first.

---

## For the assistant

`CLAUDE.md` holds the project's rules and past decisions, and applies whichever AI you are. Parts of it are written for
the owner's own computer: ignore its release and preview steps and its commit identity. Where the two files differ,
follow this one.

### Never do these

- **Push to `main`, merge a pull request, or bypass a branch rule.** Work on a branch.
- **Create or push `v*` tags, publish or edit releases, or run `scripts/preview.sh`.**
- **Use the person's real library for testing.** See [Running the app safely](#running-the-app-safely).
- **Contact a real Tonefinder analyser** unless the person asks. Even then, only read from it, unless they
  click the button themselves. Never widen the list of requests that `DeviceClient` allows: other pages on the device can
  reset it or change its firmware. Commands that Tonefinder, who make the device, designed for the
  app are different. The three Direct Control ones live in their own client (`DirectControl`), and starting a measurement
  from the app is fine when the person asks for it. Installing Tonefinder software is separate too (`FirmwareUpdater`): only
  the person presses that button, never you, and `notes/tonefinder-update.md` comes first. Any more need Tonefinder and @mouldiwarp to agree, and tests. Don't
  remove such commands from Tonefinder's own work. Test with `tools/demo/fakedevice.py --direct`, not a real analyser.
- **Commit private data:** real customer captures, device addresses, personal paths, `scripts/local.env`, or signing
  details. Check screenshots too.
- **Edit generated files by hand:** `shared/help/`, `shared/golden/*.json` and the `Generated/` folders.
- **Weaken, skip or delete a test** to make it pass.

Ask the person before you push, open a pull request or comment on GitHub, unless they've already told you to.

### Making a change

1. **Start from the latest `main`:**

   ```sh
   git fetch origin
   git switch -c short-description origin/main
   ```

   In a fork, `origin` is the fork, so sync it with this repo first.
2. **Read before editing.** [docs/building.md](docs/building.md) has the project layout, and [PARITY.md](PARITY.md)
   shows what each app does.
3. **Keep the change small.** One subject per pull request, with no unrelated tidying or reformatting.
4. **Do what the change calls for:**

   | If you change | Also do this |
   | --- | --- |
   | Anything a user can see | Make it in both apps, update `docs/`, and add an entry under `## Unreleased` in `CHANGELOG.md` |
   | Only one of the two apps | Mark the `PARITY.md` row **pending** and put "(Mac only for now)" or "(Windows only for now)" in the changelog |
   | Parsing, Tone DNA, similarity, pairing, load model, search or formatting | Change Swift and C#, then regenerate the golden files (needs a Mac) and check that the differences are the ones you intended |
   | `docs/`, `CHANGELOG.md` or a tooltip | Run HelpGen and commit what it writes |
   | The data folder format (`Store`, `Models`, `Options`) | Stop and check with the person: it needs the owner's agreement, because existing libraries, the Windows app and a companion app depend on it |

   Tooltip text goes in `shared/help-source/tooltips/`, never as literal text in the code.

### Commands

```sh
swift build -c release && swift test                        # Mac app and shared core (Mac only)
dotnet test windows/PickupLab.slnx                          # Windows core tests (Mac or Windows)
dotnet run --project tools/HelpGen                          # regenerate help and tooltips
dotnet run --project tools/HelpGen -- --check               # confirm they're up to date
PICKUPLAB_WRITE_GOLDEN=1 swift test --filter GoldenTests    # regenerate golden files (Mac only)
```

### Running the app safely

By default the app opens the person's real library, in `Documents/Pickup Lab`. Pointing `PICKUPLAB_CONFIG` at a new
settings file **isn't enough**, because a new file uses that same default folder. Set `dataRoot` before the first launch.

Mac:

```sh
mkdir -p ~/pickuplab-scratch
echo '{"dataRoot": "~/pickuplab-scratch/library"}' > ~/pickuplab-scratch/config.json
PICKUPLAB_CONFIG=~/pickuplab-scratch/config.json swift run PickupLab
```

On Windows, `windows/build/try-app.ps1` does all of this. By hand, make the same kind of file with a full path for `dataRoot` (such as `C:/pickuplab-scratch/library`), set
`$env:PICKUPLAB_CONFIG` to the file's path in PowerShell, then start the app from that window.

The apps have built-in sample pickups, so a scratch library isn't empty. Leave the device address blank. If the person
has their own copy of the app open, don't close it.

### Before opening a pull request

- Run the tests for everything you changed, and the HelpGen check if you touched docs, the changelog or tooltips.
- Read the whole diff with `git diff origin/main...HEAD` and remove anything unrelated or private.
- Use the contributor's own Git identity. GitHub's noreply address keeps their email private.

Then open the pull request against `main` in `mouldiwarp/pickup-lab`. Fill in the template, and say:

- what changed and why
- which tests you ran, and their results
- **what you didn't test**, such as "built for Windows but not run on a PC"
- which AI tool helped

Never say something was tested if it wasn't. CI then runs the Mac and Windows checks. If one fails, fix the cause and
push to the same branch. New commits clear any earlier approval, so finish your changes before asking for a review.
After that, wait for the owner: don't merge, even if GitHub offers the button.
