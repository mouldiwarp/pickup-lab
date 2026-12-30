#!/bin/zsh
# Retakes the documentation screenshots in docs/images from made-up demo pickups, never your own library.
#
#   tools/demo/screenshots.sh [section ...]     # default: all the sections below
#
# It builds the app, writes twelve demo captures, serves them from a stand-in Tonefinder on 127.0.0.1:8077,
# syncs them into a scratch library and photographs one window per section at 1440x900 (2880x1800 on Retina).
# Needs Screen Recording permission for your terminal (System Settings > Privacy & Security), and the screen
# unlocked. Runs its own copy of the app with its own settings ("demoshots" bundle id), so your library, your
# settings and the copy of Pickup Lab you're running aren't touched. import-backup.png and updates.png need
# hand-made state and aren't retaken.
set -euo pipefail
repo=${0:A:h:h:h}
work=$(mktemp -d -t pickuplab-demo)
port=8077
cd "$repo"

swift build -c release 2>&1 | tail -1
app="$work/Pickup Lab Demo.app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
cp .build/release/PickupLab "$app/Contents/MacOS/PickupLabDemo"
icon="dist/Pickup Lab.app/Contents/Resources/AppIcon.icns"; [[ -f $icon ]] && cp "$icon" "$app/Contents/Resources/" || true
cp Resources/Tonewinder.png "$app/Contents/Resources/"
version=$(grep -m1 '^## [0-9]' CHANGELOG.md | cut -c4-)
cat > "$app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleExecutable</key><string>PickupLabDemo</string>
<key>CFBundleIdentifier</key><string>io.github.pickuplab.PickupLab.demoshots</string>
<key>CFBundleName</key><string>PickupLabDemo</string>
<key>CFBundleDisplayName</key><string>Pickup Lab</string>
<key>CFBundleIconFile</key><string>AppIcon</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleShortVersionString</key><string>$version</string>
<key>CFBundleVersion</key><string>1</string>
<key>LSMinimumSystemVersion</key><string>15.0</string>
<key>NSHighResolutionCapable</key><true/>
<key>NSPrincipalClass</key><string>NSApplication</string>
</dict></plist>
PLIST
codesign --force -s - "$app" 2>/dev/null
swiftc -O tools/demo/win.swift -o "$work/win"

if curl -s -m 1 -o /dev/null "http://127.0.0.1:$port/"; then
    echo "Something is already listening on port $port; stop it first." >&2; exit 1
fi
python3 -I tools/demo/gen.py "$work/device" >/dev/null
python3 -I tools/demo/fakedevice.py "$work/device" $port --direct > "$work/fakedevice.log" 2>&1 &
server=$!
trap 'kill $server 2>/dev/null; true' EXIT
cat > "$work/config.json" <<JSON
{"dataRoot":"$work/lib","deviceHost":"127.0.0.1","devicePort":$port,"syncOnLaunch":true,
 "companyName":"Example Pickup Co.","reportSignOff":"Wound and measured by hand"}
JSON

# shot <image name> <seconds to wait> [VAR=value ...]
shot() {
    local name=$1 wait=$2; shift 2
    env PICKUPLAB_CONFIG="$work/config.json" PICKUPLAB_WINDOW_SIZE=1440x900 "$@" \
        "$app/Contents/MacOS/PickupLabDemo" > "$work/app.log" 2>&1 &
    local pid=$!
    sleep $wait
    local wid=$("$work/win" $pid | head -1 | cut -d' ' -f1)
    if [[ -n $wid ]] && screencapture -o -x -l $wid "docs/images/$name.png"; then
        echo "docs/images/$name.png"
    else
        echo "Couldn't capture $name: is Screen Recording allowed for this terminal, and the screen unlocked?" >&2
    fi
    kill $pid 2>/dev/null; wait $pid 2>/dev/null || true
}

# launch <seconds>: opens the app just long enough to sync.
launch() {
    env PICKUPLAB_CONFIG="$work/config.json" "$app/Contents/MacOS/PickupLabDemo" > "$work/app.log" 2>&1 &
    local pid=$!
    sleep $1
    kill $pid 2>/dev/null; wait $pid 2>/dev/null || true
}

# First launch syncs the demo captures into the scratch library.
shot library 8 PICKUPLAB_SECTION=library

# Then a dozen more, as a finished batch. They're left out of the Library and the Explore tools.
batch=2026-12-14_TELE
python3 -I tools/demo/gen.py "$work/device" --batch >/dev/null
launch 8
python3 -I tools/demo/batch.py "$work/lib"

all=(library bulkedit compare tonemap similar soundtarget loadsim pairing reports directcontrol batch labels devicefiles)
for s in ${@:-$all}; do
    case $s in
        library)     ;;  # taken above
        bulkedit)    shot bulkedit 4 PICKUPLAB_SECTION=bulkEdit ;;
        compare)     shot compare 4 PICKUPLAB_COMPARE=neck-paf-a2,bridge-paf-a5,p90-bridge ;;
        tonemap)     shot tonemap 4 PICKUPLAB_SECTION=toneMap ;;
        similar)     shot similar 4 PICKUPLAB_SIMILAR=hot-bridge-a5 ;;
        soundtarget) shot soundtarget 4 PICKUPLAB_SECTION=soundTarget ;;
        loadsim)     shot loadsim 4 PICKUPLAB_SECTION=loadSim ;;
        pairing)     shot pairing 4 PICKUPLAB_SECTION=pairing ;;
        reports)     shot reports 7 PICKUPLAB_REPORT=neck-paf-a2,bridge-paf-a5,p90-bridge ;;
        directcontrol) shot directcontrol 6 PICKUPLAB_SECTION=directControl ;;
        batch)       shot batch 6 PICKUPLAB_OPEN_BATCH=$batch ;;
        labels)      shot labels 6 PICKUPLAB_LABELS_BATCH=$batch ;;
        devicefiles) shot devicefiles 6 PICKUPLAB_SECTION=deviceFiles ;;
        *) echo "Unknown section $s" >&2 ;;
    esac
done
echo "Scratch files: $work"
