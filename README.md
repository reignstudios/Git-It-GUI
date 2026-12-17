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

The tests use disposable local repositories. No remote account is required. The headless Avalonia smoke test covers repository switching, shortcuts, the remote status, error messages, history, staging, canceling a blocked transfer and tab cleanup.

## Features

- Choose System, Light or Dark in **Settings → Theme**. The selection is saved on exit.
- The window starts centered, or maximized if it was maximized on exit.
- Open several repositories with **+ Open**. Each tab keeps its own commit draft, selection, history, terminal, Git worker and filesystem watcher. **Home** leaves tabs open. Use Ctrl+O to open, Ctrl+Tab to cycle and Ctrl+W to close (Command on macOS).
- Browse the built-in **History** graph across all refs or the current branch. Select a commit to inspect its files and patch, search loaded commits, or load older history. Right-click a changed file → **History** to follow its committed path across renames.
- The header shows local changes and how many commits the branch is ahead of or behind its upstream. Each full refresh also asks the server for the branch tip in the background, without fetching, and adds **Remote has new commits** when someone else has pushed.
- Pull and sync always merge, whatever `pull.rebase` is set to. Opening a repository downloads submodules that are missing and leaves existing submodule checkouts as they are.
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

## Portable downloads

Download the ZIP for your OS and processor and extract the **entire archive** into its own folder. The .NET 10 runtime and JIT are included. Git and Git LFS are still required.

- Windows: `winX-x64.zip` or `winX-arm64.zip`. Run `GitItGUI.UI.exe`.
- Linux: `linuxX-x64.zip` or `linuxX-arm64.zip`. Run `./GitItGUI.UI` (use `chmod +x GitItGUI.UI` if your extractor dropped permissions).
- macOS: `macosX-x64.zip` (Intel) or `macosX-arm64.zip` (Apple silicon). Open `Git-It-GUI.app`.

The names follow [SimpleAppHub's catalog conventions](https://github.com/zezba9000/SimpleAppHub/blob/main/SimpleAppHub/Sample/catalog.json). The capital `X` denotes a generic OS version. Each ZIP includes a root `metadata.xml` declaring the executable, with no install hooks.

### Platform notes

- Linux: use a glibc desktop with X11 or XWayland, fontconfig, and `xdg-utils` for opening files and folders. **Open file location** opens the containing folder.
- macOS: Homebrew Git and Git LFS are detected even when started outside a shell. **Open file location** selects the file in Finder. Intel Macs use Avalonia's built-in raster decoder because the current ImageMagick package ships only for Apple silicon on macOS; uncommon image and PDF previews are limited there.

For native validation, run `dotnet test GitItGUI.slnx -c Release` on the target OS. Then launch the app, open a repository using the folder picker, check file reveal and image preview, edit a file externally, return to the window and compare the change. Test both cancellation and saving in a disposable merge conflict. Cross-publishing alone does not exercise desktop integration.

## Build portable ZIPs

Install Python 3.9+ (standard library only) alongside the build prerequisites above. Check out Git LFS files before building. Run either script from the repository root to build all six targets, or pass a single .NET runtime identifier:

```powershell
.\publish.ps1
.\publish.ps1 win-arm64
```

```sh
./publish.sh
./publish.sh osx-arm64
```

Supported targets: `win-x64`, `win-arm64`, `linux-x64`, `linux-arm64`, `osx-x64`, `osx-arm64`. Both scripts use [the same packager](packaging/publish.py). It disables Native AOT, ReadyToRun, single-file publishing and trimming, preserves Unix launch permissions even on Windows, and verifies each ZIP before replacing the previous build.

Outputs go to `artifacts/<version>/`, for example `artifacts/2.0.0/`. The version defaults to `VersionPrefix` in `Directory.Build.props`; pass `--version 2.0.1` to override it. To release manually, attach the six ZIPs **without renaming them** to the matching release tag, e.g. `v2.0.0`. The scripts never tag, push or upload.

Windows binaries are unsigned. For distribution, build the macOS ZIPs on macOS or use CI so `codesign` can ad-hoc sign and verify the complete bundle. Cross-builds on other hosts rely on the SDK's apphost signature. Neither method provides Developer ID signing or notarization; OS trust warnings are possible.

## Automated builds and releases

[Desktop builds](.github/workflows/desktop.yml) builds and verifies the same six ZIPs on GitHub Actions, including on pull requests. Windows ARM64 is cross-published on x64. Tests run on Windows x64 and on both Linux and macOS architectures.

Pushes to `dev`, `main` or `master` and manual runs retain downloadable artifacts for seven days. Pushing a tag like `v2.0.0` sets the application version to `2.0.0` and creates a GitHub Release with the six ZIPs and `SHA256SUMS` **only after all jobs succeed**. Actions must be enabled, and the release job needs `contents: write` for the repository token.