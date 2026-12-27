---
name: start-change
description: Start a new piece of work on Pickup Lab from the newest main, on its own branch, with a plan first. Use when a contributor describes a feature, fix or idea they want to build.
argument-hint: [what you want to change]
---

# Start a change

The change: $ARGUMENTS (ask if it's empty).

1. Read `COLLABORATORS.md` and `CLAUDE.md`, and follow them. `PARITY.md` shows what each app already does.
2. Run `git status`. If there's unfinished work, say what it is and ask whether to share it first (`share-change`), keep
   it on its own branch, or carry on with it. Never discard it.
3. Run `git fetch origin`, and look for the same idea in open work: `gh pr list` and `gh issue list --search "<words>"`.
4. Tell the person the plan in plain language: what the user will see, which files change, how you'll test it. Say clearly
   if it touches any of these, because they need the owner's agreement **before** you build:
   - files or fields saved in the library folder, or in backups
   - commands sent to the Tonefinder, or firmware it needs
   - shared calculations (parsing, Tone DNA, similarity, pairing, load model, search, number formats)

   For those, offer to open an issue that explains the idea to @mouldiwarp, and show the text before posting it.
5. When the person agrees, create the branch: `git switch -c short-name origin/main`. One subject per branch.
6. Build it in small steps with a local commit each time something works. Add tests for new logic. Do what the table in
   `COLLABORATORS.md` calls for. On Windows only: PARITY.md shows macOS as pending, and the changelog says
   "(Windows only for now)". The owner builds the Mac version from it, so write down how the feature should behave.
7. Use `try-windows-app` so the person can see it, then suggest `share-change`.
