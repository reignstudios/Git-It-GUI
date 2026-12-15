# Shared by linux.sh and macos.sh; compatible with macOS Bash 3.2.
fail() {
    echo "$*" >&2
    exit 1
}

[[ $# == 2 ]] || fail "Usage: bash $0 <rid> <version>"
rid=$1
version=$2
[[ $version =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?$ ]] ||
    fail "Expected a version such as 1.2.3, got $version"

root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
publish="$root/GitItGUI.UI/bin/Release/net10.0/$rid/publish"
icon="$root/GitItGUI.UI/Images/AppIcon.png"
name="Git-It-GUI-$version-$rid"
artifacts="$root/artifacts"

prepare() {
    for file in GitItGUI.UI GitItGUI.UI.dll GitItGUI.UI.deps.json "$1"; do
        [[ -s "$publish/$file" ]] ||
            fail "Missing $file in $publish. Publish a self-contained, non-single-file build first."
    done
    if [[ ! -s $icon ]] || grep -q '^version https://git-lfs' "$icon"; then
        fail "Missing AppIcon.png. Check out Git LFS files before publishing."
    fi

    work=$(mktemp -d "${TMPDIR:-/tmp}/git-it-gui.XXXXXXXX")
    trap 'rm -rf "$work"' EXIT
    mkdir -p "$artifacts"
}
