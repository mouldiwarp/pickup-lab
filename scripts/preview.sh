#!/usr/bin/env bash
# Publishes a preview build for partners to try, without making a release.
#
#   scripts/preview.sh 0.3.2              builds and publishes v0.3.2-preview.N (N counts up by itself)
#   DRY_RUN=1 scripts/preview.sh 0.3.2    builds the Mac zip only: no tag, push or GitHub release
#
# What it does, from the current commit (any branch, so preview work can stay off main):
#   1. Builds the Mac app as "0.3.2-preview.N" into dist/preview/ (signed and notarized as scripts/local.env says),
#      so the copy in dist/ that may be running is left alone.
#   2. Tags the commit v0.3.2-preview.N and pushes the tag.
#   3. Creates a GitHub *pre-release* for the tag with the Mac zip and the notes below. A pre-release is never
#      "latest", so the website's Download button (releases/latest/download/PickupLab.zip) keeps giving the
#      last real release.
#   4. Pushing the tag starts .github/workflows/release.yml, which adds PickupLab-Windows-x64-<version>.zip and
#      PickupLab-Windows-arm64-<version>.zip to the pre-release about 10 minutes later.
#
# Share the pre-release's link (printed at the end). The notes are the changelog's "## Unreleased" section.
# Remove an old preview with: gh release delete v0.3.2-preview.1 --cleanup-tag
set -euo pipefail
cd "$(dirname "$0")/.."

BASE="${1:-}"
[[ "$BASE" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "Usage: scripts/preview.sh x.y.z   (the version this preview leads up to)"; exit 1; }
[[ -z "$(git status --porcelain)" ]] || { echo "Commit or stash your changes first: a preview is built from a commit."; exit 1; }
if git rev-parse -q --verify "refs/tags/v$BASE" >/dev/null; then
  echo "v$BASE is already released. Give the next version, e.g. the one in the changelog you are working towards."; exit 1
fi

# The Tonefinder software this version asks for must be downloadable; warns if it hasn't been tried on a device.
scripts/check-firmware.sh

git fetch --tags --quiet origin || true
N=1
while git rev-parse -q --verify "refs/tags/v$BASE-preview.$N" >/dev/null; do N=$((N + 1)); done
VERSION="$BASE-preview.$N"
TAG="v$VERSION"
REPO="$(gh repo view --json nameWithOwner -q .nameWithOwner)"
echo "==> Preview $VERSION from $(git rev-parse --short HEAD) on $(git rev-parse --abbrev-ref HEAD)"

DIST=dist/preview
rm -rf "$DIST"
DIST="$DIST" VERSION="$VERSION" scripts/build-app.sh
ZIP="$DIST/PickupLab-$VERSION.zip"
# build-app.sh makes the zip only when it notarizes.
if [[ ! -f "$ZIP" ]]; then
  echo "==> Not notarized: Macs will warn that the app can't be checked (right-click → Open to run it)."
  ditto -c -k --keepParent "$DIST/Pickup Lab.app" "$ZIP"
fi
MAC_ZIP="$DIST/PickupLab-Mac-$VERSION.zip"
mv "$ZIP" "$MAC_ZIP"

NOTES="$DIST/notes.md"
{
  echo "**Preview build for testing, not a release.** It may change or have problems that the next release fixes."
  echo "Keep a backup of your library (File → Export Backup on the Mac, Ctrl+Shift+B on Windows) before trying it."
  echo
  echo "- **Mac:** \`$(basename "$MAC_ZIP")\`. Unzip it, then drag Pickup Lab into Applications to replace the installed copy."
  echo "- **Windows:** \`PickupLab-Windows-x64-$VERSION.zip\` (most PCs) or \`PickupLab-Windows-arm64-$VERSION.zip\` (Arm PCs), added"
  echo "  about 10 minutes after this page appears. Unzip and run PickupLab.exe; if Windows says it protected your PC,"
  echo "  click More info, then Run anyway."
  echo
  echo "## Changes since $(git describe --tags --abbrev=0 --exclude '*-*')"
  echo
  # The "## Unreleased" section, without the blank line under its heading.
  awk '/^## Unreleased/{on=1; next} /^## /{if (on) exit} on && (started || NF) {started=1; print}' CHANGELOG.md
} > "$NOTES"

if [[ "${DRY_RUN:-0}" != 0 ]]; then
  echo "==> Dry run: built $MAC_ZIP and $NOTES. Nothing tagged, pushed or published."
  exit 0
fi

git tag -a "$TAG" -m "Pickup Lab $VERSION (preview)"
git push origin "$TAG"
gh release create "$TAG" "$MAC_ZIP" --repo "$REPO" --prerelease --latest=false \
  --title "Pickup Lab $BASE preview $N" --notes-file "$NOTES"
echo "==> Published. Share: https://github.com/$REPO/releases/tag/$TAG"
echo "    The Windows zips follow from the release workflow: gh run list --workflow release.yml --limit 1"
