#!/bin/bash
# Builds DriveSync for Linux (Avalonia, LinuxApp/) as one self-contained AppImage: no .NET needed on the target.
#
#   ./build-linux.sh                 dist/DriveSync-Linux-v<version>-x86_64.AppImage (downloads appimagetool once)
#   ./build-linux.sh --test          run the engine tests first (they also run on macOS)
#   ./build-linux.sh --arch arm64    build for 64-bit ARM instead (dist/DriveSync-Linux-v<version>-aarch64.AppImage)
#
# Needs the .NET 10 SDK. The version is the <Version> of Directory.Build.props, shared by all apps.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")" && pwd)"
VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$ROOT/Directory.Build.props" | head -1)"
ARCH=x64
TEST=0
while [ $# -gt 0 ]; do
  case "$1" in
    --test) TEST=1 ;;
    --arch) ARCH="$2"; shift ;;
    *) sed -n '2,8p' "$0"; exit 1 ;;
  esac
  shift
done
case "$ARCH" in
  x64) APPIMAGE_ARCH=x86_64 ;;
  arm64) APPIMAGE_ARCH=aarch64 ;;
  *) echo "Unknown architecture: $ARCH (x64 or arm64)" >&2; exit 1 ;;
esac

export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
OUT="$(mktemp -d -t drivesync-linux.XXXXXX)"
trap 'rm -rf "$OUT"' EXIT

if [ "$TEST" = 1 ]; then
  echo "Running the engine tests..."
  dotnet test "$ROOT/tests/DriveSync.Core.Tests" -c Release
fi

echo "Building DriveSync $VERSION for linux-$ARCH..."
dotnet publish "$ROOT/LinuxApp/DriveSync.Linux.csproj" -c Release -r "linux-$ARCH" --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o "$OUT/publish"

TOOL_DIR="${XDG_CACHE_HOME:-$HOME/.cache}/drivesync-build"
TOOL="$TOOL_DIR/appimagetool-$(uname -m).AppImage"
if [ ! -x "$TOOL" ]; then
  mkdir -p "$TOOL_DIR"
  curl -fsSL -o "$TOOL" "https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-$(uname -m).AppImage"
  chmod +x "$TOOL"
fi
APPDIR="$OUT/DriveSync.AppDir"
mkdir -p "$APPDIR/usr/bin"
cp "$OUT/publish/DriveSync" "$APPDIR/usr/bin/"
chmod +x "$APPDIR/usr/bin/DriveSync"
cp "$ROOT/LinuxApp/Assets/icon.png" "$APPDIR/drivesync.png"
cp "$ROOT/LinuxApp/Assets/icon.png" "$APPDIR/.DirIcon"
cp "$ROOT/LinuxApp/packaging/drivesync.desktop" "$APPDIR/drivesync.desktop"
printf '#!/bin/sh\nexec "$(dirname "$(readlink -f "$0")")/usr/bin/DriveSync" "$@"\n' > "$APPDIR/AppRun"
chmod +x "$APPDIR/AppRun"
mkdir -p "$ROOT/dist"
IMAGE="$ROOT/dist/DriveSync-Linux-v$VERSION-$APPIMAGE_ARCH.AppImage"
# appimagetool is an AppImage itself; extracting it avoids needing FUSE on build machines and CI runners.
ARCH="$APPIMAGE_ARCH" APPIMAGE_EXTRACT_AND_RUN=1 "$TOOL" --no-appstream "$APPDIR" "$IMAGE" >/dev/null
echo "AppImage: $IMAGE"
