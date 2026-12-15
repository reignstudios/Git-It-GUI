# Git-It-GUI
Git-It-GUI is a desktop Git client built with C#, .NET 10 and Avalonia UI. It runs Git directly so configured filters, including Git LFS, work with the same repository as your command line.

[Download releases](https://github.com/reignstudios/Git-It-GUI/releases)

## Build and run

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) or newer, [Git](https://git-scm.com/) 2.41+ and [Git LFS](https://git-lfs.com/) 1.5.5+. Make sure `git` and `git lfs` work on your PATH.

```sh
dotnet build GitItGUI.sln
dotnet run --project GitItGUI.UI
dotnet test GitItGUI.sln
```

The tests use disposable local repositories. No remote account is required.

## Features

- Choose System, Light or Dark in **Settings → Theme**. The selection is saved on exit.
- The window starts centered, or maximized if it was maximized on exit.
- Open, clone or create repositories. Manage branches, stage changes, commit and sync.
- Preview colorized text diffs and compare images. Single-page PDF previews also require [Ghostscript](https://www.ghostscript.com/download/gsdnld.html).
- Select **Compare side by side** to compare HEAD → index for staged changes or index → working tree for unstaged changes. Use F7 and Shift+F7 to navigate changes.
- Right-click a conflicted file and choose **Resolve file → Edit merge**. Choose yours, theirs or both per conflict, edit the result, then **Save and stage**. Cancel leaves that file untouched. Whole-file choices also work for binary and delete/modify conflicts.
- Built-in text comparison and editing support UTF-8 files up to 2 MiB per side. No external diff or merge program is needed. History opens `gitk` if installed.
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

For native validation, run `dotnet test GitItGUI.sln -c Release` on the target OS. Then launch the app, open a repository using the folder picker, check file reveal and image preview, edit a file externally, return to the window and compare the change. Test both cancellation and saving in a disposable merge conflict. Cross-publishing alone does not exercise desktop integration.

## Windows packaging

Publish the self-contained Windows x64 executable before building the Advanced Installer project:

```sh
dotnet publish GitItGUI.UI -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

The executable is `GitItGUI.UI/bin/Release/net10.0/win-x64/publish/GitItGUI.UI.exe`. It includes .NET but still requires Git and Git LFS.