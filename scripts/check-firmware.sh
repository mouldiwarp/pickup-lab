#!/usr/bin/env bash
# Checks the Tonefinder software this version of Pickup Lab asks users to install (shared/firmware.json).
#
#   scripts/check-firmware.sh             before a preview: warns if it hasn't been tried on a real Tonefinder
#   scripts/check-firmware.sh --release   before a full release: that is an error
#
# It downloads the file from the link the apps give, checks it is the expected one and reports the version Pickup Lab
# needs, and leaves it in firmware/ (not in Git) ready to install on a Tonefinder for testing.
set -euo pipefail
cd "$(dirname "$0")/.."

value() { sed -n "s/^ *\"$1\": *\"\([^\"]*\)\".*/\1/p" shared/firmware.json; }
sha() { if command -v sha256sum >/dev/null; then sha256sum "$1"; else shasum -a 256 "$1"; fi | cut -d' ' -f1; }
fail() { echo "Tonefinder software: $*" >&2; exit 1; }

VERSION="$(value version)"; FILE="$(value file)"; URL="$(value url)"; SHA="$(value sha256)"; TESTED="$(value testedOnDevice)"
[[ -n "$VERSION" && -n "$FILE" && -n "$URL" && -n "$SHA" ]] || fail "shared/firmware.json is incomplete"
for source in Sources/PickupLabCore/Firmware.swift windows/src/PickupLab.Core/Firmware.cs; do
  grep -qF "\"$VERSION\"" "$source" && grep -qF "\"$URL\"" "$source" && grep -qF "\"$SHA\"" "$source" || fail "$source doesn't match shared/firmware.json"
done

mkdir -p firmware
SIZE="$(value size)"
# Always downloaded afresh: the point is to check that the public link works.
curl -fsSL --retry 2 -m 120 -o "firmware/$FILE.part" "$URL" || fail "can't be downloaded from $URL"
[[ "$(sha "firmware/$FILE.part")" == "$SHA" ]] || fail "the file at $URL isn't the expected one (SHA-256 differs)"
[[ "$(wc -c < "firmware/$FILE.part" | tr -d ' ')" == "$SIZE" ]] || fail "size in shared/firmware.json is wrong"
LC_ALL=C grep -aqF "$VERSION" "firmware/$FILE.part" || fail "$FILE doesn't contain the version number $VERSION"
mv "firmware/$FILE.part" "firmware/$FILE"
echo "Tonefinder software $VERSION: the download works. Copy to install for testing: firmware/$FILE"

if [[ -z "$TESTED" ]]; then
  MSG="$VERSION hasn't been tried on a real Tonefinder. Install it, test Direct Control and Batch Measurement, then put the date in testedOnDevice."
  [[ "${1:-}" != --release ]] || fail "$MSG"
  echo "Warning: $MSG" >&2
else
  echo "Tried on a real Tonefinder: $TESTED"
fi
