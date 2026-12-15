# Git-It-GUI

<p align="center">
  <a href="ScreenShots/ChangesDark.png"><img src="ScreenShots/ChangesDark.png" alt="Git-It-GUI Changes tab in dark mode" width="49%"></a>
  <a href="ScreenShots/ChangesLight.png"><img src="ScreenShots/ChangesLight.png" alt="Git-It-GUI Changes tab in light mode" width="49%"></a>
</p>

Git-It-GUI is a desktop Git client built with C#, .NET 10 and Avalonia UI. It runs Git directly so configured filters, including Git LFS, work with the same repository as your command line.

[Download releases](https://github.com/reignstudios/Git-It-GUI/releases)

## Build and run

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) or newer, [Git](https://git-scm.com/) 2.41+ and [Git LFS](https://git-lfs.com/) 1.5.5+. Make sure `git` and `git lfs` work on your PATH.

```sh
dotnet build GitItGUI.slnx
dotnet run --project GitItGUI.UI
dotnet test GitItGUI.slnx
dotnet run --project GitItGUI.Smoke -c Release
```

The tests use disposable local repositories. No remote account is required. The headless Avalonia smoke test covers repository switching, history, staging, canceling a blocked transfer and tab cleanup.

## Features

- Choose System, Light or Dark in **Settings → Theme**. The selection is saved on exit.
- The window starts centered, or maximized if it was maximized on exit.
- Open several repositories with **+ Open**. Each tab keeps its own commit draft, selection, history, terminal, Git worker and filesystem watcher. **Home** leaves tabs open. Use Ctrl+O to open, Ctrl+Tab to cycle and Ctrl+W to close (Command on macOS).
- Browse the built-in **History** graph across all refs or the current branch. Select a commit to inspect its files and patch, search loaded commits, or load older history. Right-click a changed file → **History** to follow its committed path across renames.
- Manage branches, fetch, commit and sync. While a transfer runs, **Cancel** stops the active Git process and its children. It does not undo completed changes; interrupted clones may leave files on disk. Check local and remote state before retrying a push or pull.
- Preview colorized text diffs and compare images. Single-page PDF previews also require [Ghostscript](https://www.ghostscript.com/download/gsdnld.html).
- Select **Compare side by side** to compare HEAD → index for staged changes or index → working tree for unstaged changes. Use F7 and Shift+F7 to navigate changes.
- Select a changed row to **Stage line** or **Stage hunk** (a contiguous block of changes). Open the staged comparison to unstage instead. Replacements include both sides. Partial actions are for modified, tracked UTF-8 text; unsupported changes can still be staged as whole files.
- Right-click a conflicted file and choose **Resolve file → Edit merge**. Choose yours, theirs or both per conflict, edit the result, then **Save and stage**. Cancel leaves that file untouched. Whole-file choices also work for binary and delete/modify conflicts.
- Built-in text comparison and editing support UTF-8 files up to 2 MiB per side. No external history, diff or merge program is needed.
- Check for `.gitignore` and Git LFS, and warn before staging unresolved files.

## Settings and logs

**Settings → Changes** enables a filesystem watcher. Returning to the repository window refreshes status only after a relevant filesystem notification. Use manual refresh if your filesystem does not report changes (for example, some network mounts) or the OS runs out of watches.

Settings and logs live in `GitItGUI` under `%ProgramData%` on Windows, `$XDG_CONFIG_HOME` (usually `~/.config`) on Linux and `~/Library/Application Support` on macOS. Set `GITITGUI_DATA_HOME` to override the parent directory.

## Linux and macOS

Publish for the target machine (`linux-x64`, `linux-arm64`, `osx-arm64` for Apple silicon, or `osx-x64` for Intel):

```sh
rid=linux-x64
dotnet publish GitItGUI.UI -c Release -r "$rid" --self-contained true
cd "GitItGUI.UI/bin/Release/net10.0/$rid/publish"
chmod +x GitItGUI.UI
./GitItGUI.UI
```

Copy the entire publish directory when cross-building. These are unpackaged builds, not signed macOS app bundles or Linux installers. Git and Git LFS are still required.

- Linux: use a glibc desktop with X11 or XWayland, fontconfig, and `xdg-utils` for opening files and folders. **Open file location** opens the containing folder.
- macOS: Homebrew Git and Git LFS are detected even when started outside a shell. **Open file location** selects the file in Finder. Intel Macs use Avalonia's built-in raster decoder because the current ImageMagick package ships only for Apple silicon on macOS; uncommon image and PDF previews are limited there.

For native validation, run `dotnet test GitItGUI.slnx -c Release` on the target OS. Then launch the app, open a repository using the folder picker, check file reveal and image preview, edit a file externally, return to the window and compare the change. Test both cancellation and saving in a disposable merge conflict. Cross-publishing alone does not exercise desktop integration.

## Automated builds and releases

[Desktop builds](.github/workflows/desktop.yml) runs on GitHub Actions. Pull requests build all six targets and run tests on Windows, Linux and macOS. Windows ARM64 is cross-published on an x64 host. Linux and macOS use native x64 and ARM64 runners.

Pushes to `dev`, `main` or `master` and manual runs also produce downloadable artifacts for seven days. Pushing a tag like `v2.0.0` sets the application version to `2.0.0` and creates a GitHub Release **only after all builds and tests pass**. The release includes SHA-256 checksums and:

- Windows x64 and ARM64: per-user `.exe` installers and portable `.zip` archives.
- Linux x64 and ARM64: `.AppImage` files (mark executable after downloading).
- macOS Apple silicon and Intel: `.dmg` files with an application bundle.

Actions must be enabled, and the release job needs `contents: write` for the repository token. No personal token or signing certificates are required. Windows binaries are unsigned; macOS bundles use ad-hoc signing, not Developer ID signing or notarization. OS trust warnings are possible. Normal builds use `VersionPrefix` from `Directory.Build.props`.

## Local packaging

Publish a self-contained **directory** first, then package on the target OS. The Windows script restores a pinned Inno Setup compiler into `packaging/obj`. It can build either Windows architecture. The Linux script uses authenticated `gh` to download checksum-verified AppImage tools. The macOS script uses `codesign` and `hdiutil`. Outputs go into `artifacts/`.

```powershell
dotnet publish GitItGUI.UI -c Release -r win-x64 --self-contained true -p:Version=2.0.0
./packaging/windows.ps1 -Rid win-x64 -Version 2.0.0
```

```sh
rid=linux-x64  # or linux-arm64, osx-arm64 or osx-x64, matching the host
dotnet publish GitItGUI.UI -c Release -r "$rid" --self-contained true -p:Version=2.0.0
case "$rid" in
  linux-*) bash packaging/linux.sh "$rid" 2.0.0 ;;
  osx-*)   bash packaging/macos.sh "$rid" 2.0.0 ;;
esac
```

### Legacy Windows packaging

Publish the self-contained Windows x64 executable before building the Advanced Installer project:

```sh
dotnet publish GitItGUI.UI -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

The executable is `GitItGUI.UI/bin/Release/net10.0/win-x64/publish/GitItGUI.UI.exe`. It includes .NET but still requires Git and Git LFS.