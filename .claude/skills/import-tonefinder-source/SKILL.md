---
name: import-tonefinder-source
description: One-time import of Tonefinder's separately built Windows source (3.0.x, based on v2.0.0) into this repo as a branch. Use when Felix or Tonefinder asks to bring in, import or merge their existing 3.0.8 source folder.
argument-hint: [path to the 3.0.8 source folder]
---

# Import Tonefinder's Windows source

Source folder: $ARGUMENTS (ask for it if it's empty). Treat it as **read only**: never edit, clean, move or delete anything in it.

Read this whole file, `COLLABORATORS.md` and `CLAUDE.md` before you switch branch. The branch starts at an older version
that doesn't contain this file. To read it again later: `git show origin/main:.claude/skills/import-tonefinder-source/SKILL.md`. Explain each step in one plain sentence as you go: the person may be new to Git.

## 1. Check, without changing anything

- `git status` is clean and `git remote get-url origin` is `mouldiwarp/pickup-lab`. If there are local changes, stop and ask.
- The source folder has `windows/src/PickupLab.Core` and `windows/src/PickupLab.App`, perhaps one level down. A folder with
  only `PickupLab.exe` is a build, not source: stop and say so.
- Read `<Version>` in its `windows/Directory.Build.props` and tell the person which version you found.

## 2. Copy it onto a branch from v2.0.0

The work was based on v2.0.0, so starting there shows exactly what Tonefinder changed.

    git fetch origin --tags
    git switch -c tonefinder-3.0.8 v2.0.0

If the branch exists already, stop and ask. Then copy these from the source folder, if they're there: `windows`, `docs`,
`shared`, `tools`, `CHANGELOG.md`, `PARITY.md`. On Windows, `robocopy <from> <to> /E` with `/XD .git .vs .claude bin obj publish
TestResults` and `/XF *.exe *.zip *.pdb *.user` does it (exit codes 0 to 7 mean success). **Never use `/MIR` or `/PURGE`**, which delete files.

Don't fix, tidy or reformat anything yet. Keep any new device commands exactly as they are.

## 3. Check what changed

- Look at `git status --short` and `git diff --stat`. If nearly every file changed, compare with
  `git diff --stat --ignore-space-at-eol`: it's probably only line endings. Fix that before going on.
- Look for things that mustn't be published: real captures, customer names, device addresses, personal paths, passwords,
  keys and built programs. Unstage or leave out what you find, and tell the person.
- List files that are in v2.0.0 but not in the source folder. Don't delete them; ask whether they were removed on purpose.
- Give the person a short summary by feature, and list every new request the app sends to the Tonefinder.

Then `git add -A` (so new files are included), check `git status` once more, and commit locally as
`Import Tonefinder 3.0.8 source`.

## 4. Stop and ask before anything goes to GitHub

This repo is public, and old versions stay in its history. Ask the person this, and wait for a clear yes:

> Once I push this, anyone can read this source code, including the new commands for the Tonefinder. Are you happy for
> those to be public?

If the answer is no or not sure, **don't push**. The commit is safe on this PC. Suggest talking to Gary (@mouldiwarp).

## 5. Bring it up to date and share it

1. `git merge origin/main`. Where both sides changed the same lines, keep both intentions. Ask about any conflict that
   changes how the app behaves or what it saves.
2. Run HelpGen and `dotnet test windows/PickupLab.slnx`. Fix simple problems caused by the merge. Failures over saved data,
   file names or golden files are for the owner: list them, and don't change the tests to pass.
3. Use the `share-change` skill to push and open a **draft** pull request titled `Import Tonefinder 3.0.8`.
   One large pull request is fine this once. Leave the version number as it is, and say in the description that the
   owner will set it to 3.1.0.
