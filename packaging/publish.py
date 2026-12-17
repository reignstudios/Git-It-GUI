"""Build portable, self-contained Git-It-GUI ZIPs for SimpleAppHub."""

import argparse
import json
import os
from pathlib import Path
import plistlib
import re
import shutil
import struct
import subprocess
import sys
from tempfile import TemporaryDirectory
from xml.etree import ElementTree
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo


ROOT = Path(__file__).resolve().parents[1]
APP = "GitItGUI.UI"
ICON = ROOT / APP / "Images" / "AppIcon.png"
MAC_CONTENTS = Path("Git-It-GUI.app/Contents")
MAC_RUNTIME = "Resources/dotnet"
MAC_ENTRY = f"../{MAC_RUNTIME}/{APP}.dll"
TARGETS = {
    "win-x64": "winX-x64.zip",
    "win-arm64": "winX-arm64.zip",
    "linux-x64": "linuxX-x64.zip",
    "linux-arm64": "linuxX-arm64.zip",
    "osx-x64": "macosX-x64.zip",
    "osx-arm64": "macosX-arm64.zip",
}


def mac_bundle(contents, version):
    # codesign treats every file in MacOS as nested code. Keep only the Mach-O
    # launcher there. .NET locates the self-contained runtime beside its entry DLL.
    binaries = contents / MAC_RUNTIME
    launcher = contents / "MacOS" / APP
    launcher.parent.mkdir()
    (binaries / APP).rename(launcher)
    resources = contents / "Resources"
    # An ICNS entry can contain the original PNG, including on non-Mac hosts.
    png = ICON.read_bytes()
    width, height = struct.unpack_from(">II", png, 16)
    types = {64: b"icp6", 128: b"ic07", 256: b"ic08", 512: b"ic09", 1024: b"ic10"}
    if width != height or width not in types:
        raise ValueError(f"Unsupported icon dimensions: {width}x{height}")
    header = struct.pack(">4sI4sI", b"icns", len(png) + 16, types[width], len(png) + 8)
    (resources / "AppIcon.icns").write_bytes(header + png)
    (contents / "Info.plist").write_bytes(plistlib.dumps({
        "CFBundleIdentifier": "com.reignstudios.GitItGUI",
        "CFBundleName": "Git-It-GUI",
        "CFBundleExecutable": APP,
        "CFBundlePackageType": "APPL",
        "CFBundleIconFile": "AppIcon.icns",
        "CFBundleShortVersionString": version,
        "CFBundleVersion": version,
        "LSApplicationCategoryType": "public.app-category.developer-tools",
        "NSHighResolutionCapable": True,
    }))

    # The SDK signs the apphost when cross-publishing. Only macOS can sign
    # and verify the complete bundle. No Developer ID or notarization needed here.
    if sys.platform == "darwin":
        app = contents.parent
        for path in [*binaries.rglob("*.dylib"), binaries / "createdump", app]:
            if path.exists():
                subprocess.run(["codesign", "--force", "--sign", "-", path], check=True)
        subprocess.run(["codesign", "--verify", "--deep", "--strict", app], check=True)
    return launcher


def write_zip(payload, archive, launch):
    (payload / "metadata.xml").write_text(
        f"<metadata><launch>{launch}</launch></metadata>\n", encoding="utf-8")
    shutil.copyfile(ROOT / "LICENSE.txt", payload / "LICENSE.txt")
    with ZipFile(archive, "x") as output:
        for path in sorted(payload.rglob("*")):
            if not path.is_file():
                continue
            name = path.relative_to(payload).as_posix()
            entry = ZipInfo.from_file(path, name)
            entry.compress_type = ZIP_DEFLATED
            # ZIPs created on Windows must still extract with Unix permissions.
            entry.create_system = 3
            executable = name == launch or path.name == "createdump"
            entry.external_attr = (0o100755 if executable else 0o100644) << 16
            with path.open("rb") as source, output.open(entry, "w") as dest:
                shutil.copyfileobj(source, dest)


def verify(archive, rid, version, launch):
    with ZipFile(archive) as package:
        bad = package.testzip()
        if bad:
            raise ValueError(f"Corrupt ZIP entry: {bad}")
        manifest = ElementTree.fromstring(package.read("metadata.xml"))
        if manifest.tag != "metadata" or manifest.findtext("launch") != launch:
            raise ValueError("Invalid SimpleAppHub launch metadata")
        host = package.getinfo(launch)
        if not host.file_size or host.create_system != 3 or not (host.external_attr >> 16) & 0o111:
            raise ValueError(f"Not executable: {launch}")
        prefix = ""
        if rid.startswith("osx-"):
            executable_dir = (MAC_CONTENTS / "MacOS").as_posix() + "/"
            if [name for name in package.namelist() if name.startswith(executable_dir)] != [launch]:
                raise ValueError("Only the native launcher belongs in Contents/MacOS")
            if MAC_ENTRY.encode() + b"\0" not in package.read(host):
                raise ValueError(f"Launcher is not bound to {MAC_ENTRY}")
            prefix = (MAC_CONTENTS / MAC_RUNTIME).as_posix() + "/"
        deps = json.loads(package.read(prefix + APP + ".deps.json"))
        target = deps["runtimeTarget"]["name"]
        if not target.endswith("/" + rid) or f"{APP}/{version}" not in deps["targets"][target]:
            raise ValueError(f"Expected {rid} version {version}, got {target}")
        runtime = {"win": "{}.dll", "linux": "lib{}.so", "osx": "lib{}.dylib"}[rid.split("-")[0]]
        for name in [APP + ".dll", APP + ".runtimeconfig.json", runtime.format("hostfxr"),
                     runtime.format("hostpolicy"), runtime.format("coreclr"), runtime.format("clrjit")]:
            if package.getinfo(prefix + name).file_size == 0:
                raise ValueError(f"Empty runtime file: {name}")


def publish(rid, version, output):
    with TemporaryDirectory(dir=output) as tmp:
        payload = Path(tmp) / "payload"
        mac = rid.startswith("osx-")
        contents = payload / MAC_CONTENTS
        binaries = contents / MAC_RUNTIME if mac else payload
        options = [f"-p:MacBundleAppBinary={MAC_ENTRY}"] if mac else []
        subprocess.run([
            "dotnet", "publish", APP, "-c", "Release", "-r", rid, "-o", binaries,
            "--self-contained", "true", f"-p:Version={version}", "-p:PublishAot=false",
            "-p:PublishReadyToRun=false", "-p:PublishSingleFile=false", "-p:PublishTrimmed=false",
            "-p:DebugType=None", "-p:DebugSymbols=false", *options,
        ], cwd=ROOT, check=True)
        # Some native dependencies include their own symbols even with DebugType=None.
        for symbols in binaries.rglob("*.pdb"):
            symbols.unlink()
        host = binaries / (APP + ".exe" if rid.startswith("win-") else APP)
        if mac:
            host = mac_bundle(contents, version)
        elif rid.startswith("linux-"):
            shutil.copyfile(ICON, binaries / (APP + ".png"))

        launch = host.relative_to(payload).as_posix()
        archive = Path(tmp) / TARGETS[rid]
        write_zip(payload, archive, launch)
        verify(archive, rid, version, launch)
        destination = output / archive.name
        archive.replace(destination)
        print(f"Verified {destination}", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("rid", nargs="?", choices=["all", *TARGETS], default="all")
    parser.add_argument("--version", help="Override the project's major.minor.patch version")
    args = parser.parse_args()
    version = args.version or subprocess.check_output([
        "dotnet", "msbuild", "GitCommander/GitCommander.csproj", "-nologo",
        "-getProperty:VersionPrefix",
    ], cwd=ROOT, text=True, env={**os.environ, "DOTNET_NOLOGO": "true"}).strip()
    if not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", version):
        parser.error("Expected a version such as 2.0.0")
    if not ICON.read_bytes().startswith(b"\x89PNG\r\n\x1a\n"):
        parser.error("Missing application icon. Check out Git LFS files first.")
    output = ROOT / "artifacts" / version
    output.mkdir(parents=True, exist_ok=True)
    for rid in TARGETS if args.rid == "all" else [args.rid]:
        publish(rid, version, output)


if __name__ == "__main__":
    main()
