#!/usr/bin/env bash
# Builds PickupLab.app into dist/.
#
#   scripts/build-app.sh                       ad-hoc signed (runs on this Mac)
#   SIGN_IDENTITY="Developer ID Application: Name (TEAMID)" scripts/build-app.sh
#                                              Developer ID + hardened runtime, ready to notarize
#   NOTARY_PROFILE=pickuplab SIGN_IDENTITY=... scripts/build-app.sh
#                                              ... and notarize + staple (see README)
#   NOTARY_KEY_PATH=AuthKey_X.p8 NOTARY_KEY_ID=X NOTARY_ISSUER_ID=uuid SIGN_IDENTITY=... scripts/build-app.sh
#                                              ... same, with an App Store Connect API key
#   NOTARIZE=0                                 skip notarization for a quick local build
#
# Optional: BUNDLE_ID, VERSION, BUILD_NUMBER, ICON (path to a 1024x1024 PNG), DIST (output folder, default dist;
# scripts/preview.sh uses dist/preview so it never replaces the copy in dist/ that may be running).
#
# Any of these can also go in scripts/local.env (git-ignored), e.g. SIGN_IDENTITY=..., so every
# build is signed the same way without typing it. Values set on the command line win.
set -euo pipefail
cd "$(dirname "$0")/.."

if [[ -f scripts/local.env ]]; then
  while IFS='=' read -r k v; do
    [[ -z "$k" || "$k" == \#* ]] && continue
    [[ -z "${!k:-}" ]] && export "$k=${v%\"}" && export "$k=${!k#\"}"
  done < scripts/local.env
fi

APP_NAME="Pickup Lab"
EXEC="PickupLab"
BUNDLE_ID="${BUNDLE_ID:-io.github.pickuplab.PickupLab}"
# Building a release (VERSION=x.y.z): the Tonefinder software it needs must be published and tried on a real device.
if [[ "${VERSION:-}" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then scripts/check-firmware.sh --release; fi
# The latest release tag; preview tags (v0.3.2-preview.1) are skipped.
VERSION="${VERSION:-$(git describe --tags --abbrev=0 --exclude '*-*' 2>/dev/null | sed 's/^v//' || true)}"
VERSION="${VERSION:-0.1.0}"
BUILD_NUMBER="${BUILD_NUMBER:-$(git rev-list --count HEAD 2>/dev/null || echo 1)}"
ICON="${ICON:-Resources/AppIcon.png}"

echo "==> Building release binary"
swift build -c release --arch arm64 --arch x86_64 --product "$EXEC" 2>/dev/null \
  || swift build -c release --product "$EXEC"
BIN="$(swift build -c release --show-bin-path 2>/dev/null)/$EXEC"
[[ -x "$BIN" ]] || BIN="$(find .build -path '*Release*' -name "$EXEC" -type f -perm -111 | head -1)"
[[ -x "$BIN" ]] || { echo "Could not find built binary"; exit 1; }

DIST="${DIST:-dist}"
APP="$DIST/$APP_NAME.app"
mkdir -p "$DIST"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp "$BIN" "$APP/Contents/MacOS/$EXEC"

# The Help window's pages (built from docs/ by tools/HelpGen). Copied before signing so the seal covers them.
[[ -f shared/help/index.html ]] || { echo "shared/help is missing: run dotnet run --project tools/HelpGen"; exit 1; }
cp -R shared/help "$APP/Contents/Resources/Help"
# Tonewinder's logo, for the sidebar and the About window (made by scripts/make-tonewinder-logo.swift).
cp Resources/Tonewinder.png "$APP/Contents/Resources/Tonewinder.png"

ICON_KEY=""
if [[ -f "$ICON" ]]; then
  echo "==> Making icon from $ICON"
  SET="$(mktemp -d)/AppIcon.iconset"; mkdir -p "$SET"
  for s in 16 32 128 256 512; do
    sips -z $s $s "$ICON" --out "$SET/icon_${s}x${s}.png" >/dev/null
    sips -z $((s*2)) $((s*2)) "$ICON" --out "$SET/icon_${s}x${s}@2x.png" >/dev/null
  done
  iconutil -c icns "$SET" -o "$APP/Contents/Resources/AppIcon.icns"
  ICON_KEY="<key>CFBundleIconFile</key><string>AppIcon</string>"
fi

cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>$APP_NAME</string>
  <key>CFBundleDisplayName</key><string>$APP_NAME</string>
  <key>CFBundleExecutable</key><string>$EXEC</string>
  <key>CFBundleIdentifier</key><string>$BUNDLE_ID</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$VERSION</string>
  <key>CFBundleVersion</key><string>$BUILD_NUMBER</string>
  <key>LSMinimumSystemVersion</key><string>15.0</string>
  <key>LSApplicationCategoryType</key><string>public.app-category.music</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSPrincipalClass</key><string>NSApplication</string>
  <key>NSLocalNetworkUsageDescription</key>
  <string>Pickup Lab reads capture files from your Tonefinder analyser on the local network. It starts measurements, deletes files or updates the device only when you ask it to.</string>
  <key>NSBonjourServices</key><array><string>_pickuplab._tcp</string></array>
  <key>NSHumanReadableCopyright</key><string>MIT licensed. Pickup Lab contributors.</string>
  $ICON_KEY
</dict>
</plist>
PLIST

if [[ -n "${SIGN_IDENTITY:-}" ]]; then
  echo "==> Signing with: $SIGN_IDENTITY (hardened runtime)"
  codesign --force --timestamp --options runtime \
    --entitlements Resources/PickupLab.entitlements \
    --sign "$SIGN_IDENTITY" "$APP"
else
  echo "==> Ad-hoc signing (local use only; set SIGN_IDENTITY to distribute)"
  codesign --force --sign - "$APP"
fi
codesign --verify --strict --verbose=1 "$APP"

# Notarize with a keychain profile (NOTARY_PROFILE) or an App Store Connect API key
# (NOTARY_KEY_PATH + NOTARY_KEY_ID + NOTARY_ISSUER_ID).
NOTARY_AUTH=()
if [[ -n "${NOTARY_KEY_PATH:-}" ]]; then
  NOTARY_AUTH=(--key "${NOTARY_KEY_PATH/#\~/$HOME}" --key-id "${NOTARY_KEY_ID:?NOTARY_KEY_ID}" --issuer "${NOTARY_ISSUER_ID:?NOTARY_ISSUER_ID}")
elif [[ -n "${NOTARY_PROFILE:-}" ]]; then
  NOTARY_AUTH=(--keychain-profile "$NOTARY_PROFILE")
fi
if [[ ${#NOTARY_AUTH[@]} -gt 0 && "${NOTARIZE:-1}" != 0 ]]; then
  [[ -n "${SIGN_IDENTITY:-}" ]] || { echo "Notarization needs SIGN_IDENTITY"; exit 1; }
  echo "==> Notarizing"
  ZIP="$DIST/PickupLab-$VERSION.zip"
  ditto -c -k --keepParent "$APP" "$ZIP"
  xcrun notarytool submit "$ZIP" "${NOTARY_AUTH[@]}" --wait --timeout 30m
  xcrun stapler staple "$APP"
  rm -f "$ZIP"
  ditto -c -k --keepParent "$APP" "$ZIP"
  spctl --assess --type execute --verbose "$APP"
  echo "==> Notarized: $ZIP"
fi

echo "==> Built $APP ($VERSION build $BUILD_NUMBER)"
