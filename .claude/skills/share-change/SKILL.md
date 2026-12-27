---
name: share-change
description: Check, commit and push the current branch, open or update its pull request, and follow the GitHub checks. Use when a contributor says their work is ready, or asks to share, push, send or submit it.
---

# Share a change

Being asked to share means you may commit, push this branch and open or update its pull request. It never means merging,
tagging, releasing or pushing to `main`.

1. **Right branch.** If you're on `main`, create a branch first: `git switch -c short-name` keeps the work. If `gh auth status`
   fails, ask the person to run `gh auth login`.
2. **Checks.** Run HelpGen if `docs/`, the changelog or a tooltip changed, then:

       dotnet run --project tools/HelpGen -- --check
       dotnet test windows/PickupLab.slnx

   Fix the cause of a failure. Never skip or weaken a test. Golden files can only be rewritten on a Mac: if they need to
   change, say so in the pull request and leave them.
3. **Read the whole diff** (`git status`, `git diff origin/main`). Take out unrelated edits, captures, customer details,
   device addresses, personal paths, passwords and built programs. **This repo is public:** if the diff adds a new command
   for the Tonefinder, ask the person to confirm that it can be public before you push.
4. **Private email.** `git config user.email` should end in `users.noreply.github.com`. If it doesn't, get the number and
   login from `gh api user` and set `<id>+<login>@users.noreply.github.com` for this repo.
5. **Commit and push:** `git push -u origin HEAD`. Never use `--force`. If the push is refused, stop and explain why.
6. **Pull request.** `gh pr view` shows whether there is one. If not, fill in `.github/pull_request_template.md` and use
   `gh pr create --draft --base main --title "..." --body-file <file>`. Say honestly what wasn't tested. Keep the file
   outside the repo.
7. **GitHub's checks.** `gh pr checks --watch` (about ten minutes). For a failure, read `gh run view <run id> --log-failed`,
   fix it and push again. If only the Mac check fails, or the golden files do, explain it in the pull request and leave
   it to the owner.
8. **Finish.** Give the person the link. When they say it's done and tested, run `gh pr ready`. Only @mouldiwarp merges.

If the owner asks for changes, read them with `gh pr view --comments` and `gh api repos/mouldiwarp/pickup-lab/pulls/<number>/comments`,
agree what to do with the person, then run these steps again on the same branch.

If `main` has moved on, use `git merge origin/main`, not a rebase. Ask about any conflict where you'd have to choose
how the app behaves. `git merge --abort` goes back safely.
