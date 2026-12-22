#!/usr/bin/env bash
# Build a menu-bar-only SitStand.app for macOS.
#
#   ./scripts/bundle-macos.sh            # Apple Silicon (osx-arm64)
#   ./scripts/bundle-macos.sh osx-x64    # Intel
#   OFFICIAL_RELEASE=true ./scripts/bundle-macos.sh   # release build, without the -dev label
#
# Produces artifacts/SitStand.app, ad-hoc signed so it launches on the machine that built it.
# For other machines you need a Developer ID certificate and notarization — see README.
set -euo pipefail

RID="${1:-osx-arm64}"
CONFIG="${CONFIG:-Release}"
OFFICIAL_RELEASE="${OFFICIAL_RELEASE:-false}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
PROJECT="$ROOT/src/SitStand.App/SitStand.App.csproj"
PUBLISH="$ROOT/artifacts/publish-$RID"
APP="$ROOT/artifacts/SitStand.app"

# The version lives in Directory.Build.props. Info.plist takes the numeric VersionPrefix, which is all macOS
# accepts there; the About window shows the full version, development label and commit.
VERSION="$(dotnet msbuild "$PROJECT" -getProperty:VersionPrefix -p:OfficialRelease="$OFFICIAL_RELEASE")"
FULL_VERSION="$(dotnet msbuild "$PROJECT" -getProperty:Version -p:OfficialRelease="$OFFICIAL_RELEASE")"

echo "→ publishing SitStand $FULL_VERSION for $RID ($CONFIG)"
dotnet publish "$PROJECT" \
  -c "$CONFIG" -r "$RID" --self-contained true \
  -p:PublishSingleFile=false -p:DebugType=none \
  -p:OfficialRelease="$OFFICIAL_RELEASE" \
  -o "$PUBLISH"

echo "→ assembling $APP"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp -R "$PUBLISH/." "$APP/Contents/MacOS/"
cp "$ROOT/src/SitStand.App/macos/Info.plist" "$APP/Contents/Info.plist"
chmod +x "$APP/Contents/MacOS/SitStand"
/usr/libexec/PlistBuddy \
  -c "Set :CFBundleShortVersionString $VERSION" \
  -c "Set :CFBundleVersion $VERSION" \
  "$APP/Contents/Info.plist"

# Info.plist names this file in CFBundleIconFile. Regenerate it with: dotnet run scripts/generate-icons.cs
cp "$ROOT/src/SitStand.App/macos/AppIcon.icns" "$APP/Contents/Resources/AppIcon.icns"

echo "→ ad-hoc signing"
codesign --force --deep --sign - "$APP"

echo "✓ $APP (version $VERSION)"
echo "  open \"$APP\"        # run it"
echo "  If Gatekeeper complains after copying elsewhere: xattr -dr com.apple.quarantine \"$APP\""
