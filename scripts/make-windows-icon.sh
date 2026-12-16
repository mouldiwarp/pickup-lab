#!/usr/bin/env bash
# Makes the Windows app's icon files from the same drawing as the Mac icon (scripts/make-icon.swift):
#
#   windows/src/PickupLab.App/Assets/PickupLab.ico   PickupLab.exe, the window and the taskbar
#                                                    (16, 20, 24, 32, 40, 48, 64, 128 and 256 px, each drawn at
#                                                    its own size so the small ones stay crisp)
#   windows/src/PickupLab.App/Assets/Logo.png        the logo beside the app name in the sidebar (128 px)
#
# Runs on a Mac. The results are committed, so the Windows build doesn't need this. Rerun after changing the icon.
set -euo pipefail
cd "$(dirname "$0")/.."

OUT=windows/src/PickupLab.App/Assets
TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT
mkdir -p "$OUT"

SIZES=(16 20 24 32 40 48 64 128 256)
for s in "${SIZES[@]}"; do
  swift scripts/make-icon.swift "$TMP/$s.png" "$s" >/dev/null
done
cp "$TMP/128.png" "$OUT/Logo.png"

# An .ico is a small directory followed by the images. Windows Vista and later read PNG images inside it.
python3 -I - "$OUT/PickupLab.ico" "$TMP" "${SIZES[@]}" <<'PY'
import struct, sys
out, folder, sizes = sys.argv[1], sys.argv[2], [int(s) for s in sys.argv[3:]]
images = [open(f"{folder}/{s}.png", "rb").read() for s in sizes]
offset = 6 + 16 * len(images)
head = struct.pack("<HHH", 0, 1, len(images))
for s, data in zip(sizes, images):
    side = 0 if s >= 256 else s          # 0 means 256 in an .ico directory
    head += struct.pack("<BBBBHHII", side, side, 0, 0, 1, 32, len(data), offset)
    offset += len(data)
with open(out, "wb") as f:
    f.write(head + b"".join(images))
PY
echo "Wrote $OUT/PickupLab.ico and $OUT/Logo.png"
