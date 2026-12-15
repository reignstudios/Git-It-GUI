#!/usr/bin/env bash
set -euo pipefail
source "$(dirname "$0")/common.sh"

[[ $(uname -s) == Linux ]] || fail "AppImage packaging requires Linux"
arch=$(uname -m)
case "$rid:$arch" in
    linux-x64:x86_64)
        tool_sha=ed4ce84f0d9caff66f50bcca6ff6f35aae54ce8135408b3fa33abfc3cb384eb0
        runtime_sha=2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d
        ;;
    linux-arm64:aarch64)
        tool_sha=f0837e7448a0c1e4e650a93bb3e85802546e60654ef287576f46c71c126a9158
        runtime_sha=00cbdfcf917cc6c0ff6d3347d59e0ca1f7f45a6df1a428a0d6d8a78664d87444
        ;;
    *) fail "Expected linux-x64 or linux-arm64 matching this runner ($arch)" ;;
esac
prepare libcoreclr.so
cd "$work"

# Pin both downloads: otherwise appimagetool fetches a rolling runtime at build time.
gh release download 1.9.1 --repo AppImage/appimagetool \
    --pattern "appimagetool-$arch.AppImage" --output appimagetool
gh release download 20251108 --repo AppImage/type2-runtime \
    --pattern "runtime-$arch" --output runtime
sha256sum --check <<EOF
$tool_sha  appimagetool
$runtime_sha  runtime
EOF
chmod +x appimagetool

mkdir -p AppDir/usr/bin
cp -a "$publish/." AppDir/usr/bin/
chmod +x AppDir/usr/bin/GitItGUI.UI
ln -s usr/bin/GitItGUI.UI AppDir/AppRun
cp "$icon" AppDir/git-it-gui.png
cat > AppDir/git-it-gui.desktop <<'EOF'
[Desktop Entry]
Type=Application
Name=Git-It-GUI
Exec=GitItGUI.UI
Icon=git-it-gui
Categories=Development;RevisionControl;
Terminal=false
EOF

# Build and check the payload without requiring a FUSE mount or graphical session.
ARCH="$arch" VERSION="$version" ./appimagetool --appimage-extract-and-run \
    --runtime-file "$work/runtime" AppDir "$name.AppImage"
chmod +x "$name.AppImage"
"./$name.AppImage" --appimage-extract >/dev/null
[[ -x squashfs-root/AppRun ]] || fail "Missing executable in AppImage"
mv -f "$name.AppImage" "$artifacts/"
