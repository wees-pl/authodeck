#!/bin/bash
# Builds AuthoDeck.app next to this script. Run it on a Mac: ./make-mac-app.sh
set -euo pipefail
cd "$(dirname "$0")"
[ "$(uname -m)" = arm64 ] && rid=osx-arm64 || rid=osx-x64
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
app="$work/AuthoDeck.app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources" "$work/icon.iconset"

# .NET itself goes into the app, so it starts with a double click whatever else is installed.
dotnet publish AuthoDeckApp.csproj -c Release -r "$rid" --self-contained true -o "$app/Contents/MacOS" --nologo -v quiet

for size in 16 32 128 256 512; do
  sips -z $size $size icon.png --out "$work/icon.iconset/icon_${size}x${size}.png" >/dev/null
  sips -z $((size * 2)) $((size * 2)) icon.png --out "$work/icon.iconset/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil -c icns "$work/icon.iconset" -o "$app/Contents/Resources/AuthoDeck.icns"

cat > "$app/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>CFBundleName</key><string>AuthoDeck</string>
  <key>CFBundleDisplayName</key><string>AuthoDeck</string>
  <key>CFBundleIdentifier</key><string>pl.wees.authodeck</string>
  <key>CFBundleExecutable</key><string>AuthoDeckApp</string>
  <key>CFBundleIconFile</key><string>AuthoDeck</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>0.1.0</string>
  <key>CFBundleVersion</key><string>1</string>
  <key>LSMinimumSystemVersion</key><string>14.5</string>
  <key>LSApplicationCategoryType</key><string>public.app-category.music</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSRequiresAquaSystemAppearance</key><false/>
  <key>NSAppTransportSecurity</key><dict><key>NSAllowsLocalNetworking</key><true/></dict>
</dict></plist>
PLIST

# Seals the whole app for this Mac. To give it to other people it needs an Apple Developer ID and notarization.
codesign --force --deep --sign - "$app"
codesign --verify --deep --strict "$app"

rm -rf AuthoDeck.app
mv "$app" AuthoDeck.app
echo "Done: $PWD/AuthoDeck.app"
