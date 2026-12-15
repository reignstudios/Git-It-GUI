#!/usr/bin/env bash
set -euo pipefail
source "$(dirname "$0")/common.sh"

[[ $(uname -s) == Darwin ]] || fail "DMG packaging requires macOS"
arch=$(uname -m)
case "$rid:$arch" in
    osx-x64:x86_64|osx-arm64:arm64) ;;
    *) fail "Expected osx-x64 or osx-arm64 matching this runner ($arch)" ;;
esac
prepare libcoreclr.dylib
app="$work/image/Git-It-GUI.app"
bin="$app/Contents/MacOS"
resources="$app/Contents/Resources"
iconset="$work/AppIcon.iconset"
mkdir -p "$bin" "$resources" "$iconset"
ditto "$publish" "$bin"
chmod +x "$bin/GitItGUI.UI"

for size in 16 32 128 256 512; do
    sips -z "$size" "$size" "$icon" --out "$iconset/icon_${size}x${size}.png" >/dev/null
    double=$((size * 2))
    sips -z "$double" "$double" "$icon" --out "$iconset/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil -c icns "$iconset" -o "$resources/AppIcon.icns"

numeric_version=${version%%[-+]*}
cat > "$app/Contents/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleIdentifier</key><string>com.reignstudios.GitItGUI</string>
    <key>CFBundleName</key><string>Git-It-GUI</string>
    <key>CFBundleExecutable</key><string>GitItGUI.UI</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleIconFile</key><string>AppIcon.icns</string>
    <key>CFBundleShortVersionString</key><string>$numeric_version</string>
    <key>CFBundleVersion</key><string>$numeric_version</string>
    <key>LSApplicationCategoryType</key><string>public.app-category.developer-tools</string>
    <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
EOF
plutil -lint "$app/Contents/Info.plist"

# Ad-hoc sign native code inside out, without enabling hardened runtime or notarization.
while IFS= read -r -d '' path; do
    if [[ $(file -b "$path") == Mach-O* ]]; then
        codesign --force --sign - "$path"
    fi
done < <(find "$bin" -type f -print0)
codesign --force --sign - "$app"
codesign --verify --deep --strict "$app"

ln -s /Applications "$work/image/Applications"
hdiutil create -volname Git-It-GUI -srcfolder "$work/image" -format UDZO "$work/$name.dmg"
hdiutil verify "$work/$name.dmg"
mv -f "$work/$name.dmg" "$artifacts/"
