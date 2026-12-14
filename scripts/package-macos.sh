#!/usr/bin/env bash
# Builds "Ghost Pen.app" for one Mac architecture, signs it ad hoc and zips it.
# Runs on macOS only (it needs sips, iconutil, codesign and ditto); the macOS workflow calls it.
# Usage: scripts/package-macos.sh osx-arm64|osx-x64 <version> <output folder>
set -euo pipefail
RID="$1"; VERSION="$2"; OUT="$3"
ARCH="${RID#osx-}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
APP="$OUT/$ARCH/Ghost Pen.app"

rm -rf "$OUT/$ARCH"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
# A plain self-contained publish (not single-file): codesign then signs every native library in place.
dotnet publish "$ROOT/GhostPen" -c Release -r "$RID" --self-contained true -o "$APP/Contents/MacOS"
rm -f "$APP/Contents/MacOS/"*.pdb
sed "s/@VERSION@/$VERSION/g" "$ROOT/GhostPen/Mac/Info.plist" > "$APP/Contents/Info.plist"

# App icon from the same PNG the Windows build uses.
ICONSET="$OUT/GhostPen.iconset"
rm -rf "$ICONSET"; mkdir -p "$ICONSET"
for s in 16 32 128 256 512; do
  sips -z "$s" "$s" "$ROOT/GhostPen/Assets/icon.png" --out "$ICONSET/icon_${s}x${s}.png" >/dev/null
  sips -z "$((s * 2))" "$((s * 2))" "$ROOT/GhostPen/Assets/icon.png" --out "$ICONSET/icon_${s}x${s}@2x.png" >/dev/null
done
iconutil -c icns "$ICONSET" -o "$APP/Contents/Resources/GhostPen.icns"
rm -rf "$ICONSET"

# Ad hoc signature: Apple Silicon refuses unsigned code. It is not a Developer ID signature, so Gatekeeper
# still asks the user to allow the app once (see the README).
codesign --force --deep --sign - "$APP"
codesign --verify --deep --strict "$APP"

ZIP="GhostPen-$VERSION-macos-$ARCH-alpha-untested.zip"
(cd "$OUT/$ARCH" && ditto -c -k --keepParent "Ghost Pen.app" "../$ZIP")
(cd "$OUT" && shasum -a 256 "$ZIP")
