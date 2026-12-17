#!/bin/bash
# Builds DriveSync for macOS (native Objective-C / AppKit, the UI layer of JuiceDownloader), installs it into
# /Applications, clears the quarantine flag and opens it.
#
#   ./build.sh            build, install into /Applications and open the app
#   ./build.sh --test     run the self-test first (engine and settings, in /tmp)
#   ./build.sh --no-open  build and install only
#   ./build.sh --dmg      also write dist/DriveSync-macOS-v<version>.dmg (app, Applications link, "Allow … to open")
#
# INSTALL_DIR=~/Applications ./build.sh installs somewhere else. Only the Xcode Command Line Tools are needed.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")" && pwd)"
NAME="DriveSync"
DEST="${INSTALL_DIR:-/Applications}"
BUNDLE_ID="io.github.kreal-dev.DriveSync"
# One version for all three apps: the <Version> of Directory.Build.props.
VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$ROOT/Directory.Build.props" | head -1)"
TEST=0
OPEN=1
DMG=0
for arg in "$@"; do
  case "$arg" in
    --test) TEST=1 ;;
    --no-open) OPEN=0 ;;
    --dmg) DMG=1 ;;
    *) sed -n '2,10p' "$0"; exit 1 ;;
  esac
done

SDK="$(xcrun --sdk macosx --show-sdk-path)"
CLANG="$(xcrun --sdk macosx --find clang)"
CFLAGS=(-fobjc-arc -O2 -Wall -Wno-unused-parameter -mmacosx-version-min=13.0 -isysroot "$SDK")

# Build outside the project: iCloud Documents attaches extended attributes, and codesign refuses bundles with them.
OUT="$(mktemp -d -t drivesync)"
trap 'rm -rf "$OUT"' EXIT
APP="$OUT/$NAME.app"

echo "Building $NAME..."
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources/ru.lproj"
"$CLANG" "${CFLAGS[@]}" -arch arm64 -arch x86_64 \
  -framework Cocoa -framework QuartzCore -framework CoreServices -framework ServiceManagement -framework UniformTypeIdentifiers \
  "$ROOT"/Sources/*.m -o "$APP/Contents/MacOS/$NAME"

if [ "$TEST" = 1 ]; then
  echo "Running the self-test..."
  "$APP/Contents/MacOS/$NAME" --selftest
fi

cp "$ROOT/Resources/Info.plist" "$APP/Contents/Info.plist"
/usr/libexec/PlistBuddy -c "Set :CFBundleShortVersionString $VERSION" "$APP/Contents/Info.plist"
[ -f "$ROOT/Resources/AppIcon.icns" ] && cp "$ROOT/Resources/AppIcon.icns" "$APP/Contents/Resources/" \
  && /usr/libexec/PlistBuddy -c "Add :CFBundleIconFile string AppIcon" "$APP/Contents/Info.plist"
printf 'APPL????' > "$APP/Contents/PkgInfo"
xattr -cr "$APP"
codesign --force --deep --sign - "$APP" >/dev/null 2>&1
codesign --verify --strict "$APP"

if [ "$DMG" = 1 ]; then
  # The app next to a link to Applications; the script next to them clears the quarantine flag the download put on
  # the unnotarized app (copying it to Applications first if needed) and opens it.
  STAGE="$OUT/dmg"
  mkdir -p "$STAGE" "$ROOT/dist"
  ditto "$APP" "$STAGE/$NAME.app"
  ln -s /Applications "$STAGE/Applications"
  cat > "$STAGE/Allow DriveSync to open.command" <<'SCRIPT'
#!/bin/bash
# Clears the quarantine flag from DriveSync in Applications so it opens with a double-click.
# Copies it there from this disk image first when it is not installed yet.
APP="/Applications/DriveSync.app"
HERE="$(cd "$(dirname "$0")" && pwd)"
if [ ! -d "$APP" ]; then
  echo "Copying DriveSync to Applications..."
  ditto "$HERE/DriveSync.app" "$APP" || { echo "Could not copy it. Drag DriveSync onto Applications, then run this again."; exit 1; }
fi
xattr -dr com.apple.quarantine "$APP" 2>/dev/null || sudo xattr -dr com.apple.quarantine "$APP"
echo "Done: DriveSync is allowed to open."
open "$APP"
SCRIPT
  chmod +x "$STAGE/Allow DriveSync to open.command"
  DMGFILE="$ROOT/dist/$NAME-macOS-v$VERSION.dmg"
  rm -f "$DMGFILE"
  hdiutil create -volname "$NAME" -srcfolder "$STAGE" -fs HFS+ -format UDZO -ov "$DMGFILE" >/dev/null
  echo "Release disk image: $DMGFILE"
fi

# Quit a running copy first; if it refuses, leave the installed version alone.
if pgrep -x "$NAME" >/dev/null 2>&1; then
  echo "Quitting the running DriveSync..."
  osascript -e "tell application id \"$BUNDLE_ID\" to quit" >/dev/null 2>&1 || true
  for _ in $(seq 1 50); do
    pgrep -x "$NAME" >/dev/null 2>&1 || break
    sleep 0.2
  done
  if pgrep -x "$NAME" >/dev/null 2>&1; then
    echo "DriveSync is still running. Quit it and run the build again." >&2
    exit 1
  fi
fi

mkdir -p "$DEST"
rm -rf "$DEST/$NAME.app"
ditto "$APP" "$DEST/$NAME.app"
# A copy that came through a browser or AirDrop carries the quarantine flag; Gatekeeper would refuse the
# unnotarized app. Clearing it here makes the installed copy open with a double-click.
xattr -dr com.apple.quarantine "$DEST/$NAME.app" 2>/dev/null || true
echo "Installed: $DEST/$NAME.app"

# Opened right away, except with --no-open, on a CI runner or with NO_OPEN=1.
[ "$OPEN" = 1 ] && [ -z "${CI:-}${NO_OPEN:-}" ] && open "$DEST/$NAME.app"
exit 0
