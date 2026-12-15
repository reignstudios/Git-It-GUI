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
- Open, clone or create repositories. Manage branches, stage changes, commit and sync.
- Preview colorized text diffs and compare images. Single-page PDF previews also require [Ghostscript](https://www.ghostscript.com/download/gsdnld.html).
- Review staged and unstaged edits separately, including partial changes to a single file.
- Check for `.gitignore` and Git LFS, and warn before staging unresolved files.
- Use Meld, KDiff3, P4Merge or DiffMerge without modifying `.gitconfig`. History opens `gitk` if installed.

## Settings and logs

On Windows, existing settings and logs remain under `%ProgramData%\GitItGUI`. On other platforms the app uses the application data directory. Set `GITITGUI_DATA_HOME` to use a different parent directory for `GitItGUI/GitItGUI_Settings.xml` and `GitItGUI/logs.txt`.

## Windows packaging

Publish the self-contained Windows x64 executable before building the Advanced Installer project:

```sh
dotnet publish GitItGUI.UI -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

The executable is `GitItGUI.UI/bin/Release/net10.0/win-x64/publish/GitItGUI.UI.exe`. It includes .NET but still requires Git and Git LFS.