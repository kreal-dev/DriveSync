<p align="center">
  <img src="docs/logo.png" width="112" alt="DriveSync logo">
</p>

<h1 align="center">DriveSync</h1>

<p align="center">
  <b>Your computer's folders, kept on an external drive. By themselves.</b><br>
  For macOS, Windows and Linux. Tick Downloads, Documents, Music, Pictures, whatever you like: every change lands on the drive seconds later, and nothing on the drive is ever deleted.
</p>

<p align="center">
  <img src="https://img.shields.io/badge/macOS-13%2B-000000?logo=apple" alt="macOS 13+">
  <img src="https://img.shields.io/badge/Windows-10%20%2F%2011-0078D4?logo=windows" alt="Windows 10 and 11">
  <img src="https://img.shields.io/badge/Linux-x64-FCC624?logo=linux&logoColor=black" alt="Linux x64">
  <img src="https://img.shields.io/badge/languages-EN%20%2F%20RU-22D3EE" alt="English and Russian">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-34D399" alt="MIT"></a>
</p>

<p align="center">
  <img src="docs/folders-dark.png" width="900" alt="DriveSync: the drive, the ticked folders and their state">
</p>

## What it does

- **Pick the folders.** Every folder in your home folder is listed, except the system ones (Library and Applications on a Mac, AppData on Windows, hidden folders everywhere). Tick the ones to keep on the drive, or add any other folder with *Add Folder…* at the bottom of the list, for example one from `Library/Application Support`. The choice is remembered. *Settings → Offer folders from* lists the subfolders of another folder instead of the home folder.
- **Put each folder where you want it.** By default a folder lands at the drive's root under its own name. The settings button in its row picks any other place on the drive, such as `AppData/Roaming/Photo Organizer`. The place is kept relative to the drive, so it moves with you to another drive.
  <p align="center"><img src="docs/folder-settings.png" width="800" alt="Folder Settings: where the folder goes on the drive, Add or Mirror, Compare with Drive"></p>

- **Add, or Mirror either way.** A folder either adds (new and changed files go to the drive, nothing is removed) or mirrors. *Mirror: MacOSx → 9100PRO* keeps the drive's copy exactly like the computer's, whatever you do there. *Mirror: 9100PRO → MacOSx* is the other way: you work on the external drive, DriveSync watches it, and the computer's copy follows. Whatever the mirrored side lacks goes to that side's Trash. Before a mirror is turned on, DriveSync counts and lists what would go.
- **Compare, then make one side an exact copy.** *Compare with Drive…* shows what is only on one side, only on the other, and what differs (and on which side it is newer). *Like MacOSx* makes the drive an exact copy of the computer; *Like 9100PRO* makes the computer one of the drive.
- **Nothing happens before you say so.** On first launch DriveSync copies nothing: choose the drive, tick the folders, set each one's place and mode, then press *Start Syncing*. What either replaces or removes goes to that side's Trash, and the sheet says how many before you press.
  <p align="center"><img src="docs/compare.png" width="800" alt="Compare: only on this Mac, only on the drive, different; Like the Drive, Like This Mac"></p>

- **Several drives.** *Change Drive* lists the connected drives with their free space and the ones used before, so switching to another drive is one click.
- **Settings in a file.** *Export…* writes every setting (the drive, the folders with their places and modes, the exclusions) to a file; *Import…* loads it here or on another computer. Paths under the home folder are written as `~/…`, so the file fits another user.
- **Keeps up by itself.** DriveSync watches the ticked folders. A file you save, download or move in is on the drive about two seconds later.
- **Catches up when the drive comes back.** Plug the drive in and every ticked folder is compared and brought up to date. While it stays connected, a full check also runs every hour.
- **Never deletes anything on the drive** unless you ask for it (Mirror, or *Like This Mac*). By default it is a growing archive: delete a file on the computer and the drive keeps its copy.
- **Never overwrites a newer file.** If the drive's copy is newer, for example because you edited it on another computer, it stays as it is.
- **Shows what the drive has that the computer doesn't.** After each pass DriveSync looks the other way too. Files that exist only on the drive, or are newer there, show up on the folder as *Newer on drive: 12 · 340 MB*. Click it for the list (each file marked *new* or *newer*, with its size) and *Take* to bring them back; any older version the computer had goes to the Trash or Recycle Bin, so you can get it back.
  <p align="center"><img src="docs/newer.png" width="800" alt="The list of files newer on the drive, with Take"></p>

- **Says what went wrong.** A folder with errors shows *Errors: N*; click it to see what was not copied and why, and *Try Again*.
- **Safe copies.** Each file is written under a temporary name, flushed to the drive, given the original's modification time and then renamed, so a pulled cable never leaves half a file under the real name.
- **Fits your screen.** The window opens at 80 % of the screen, then remembers its size and place.
- **Lives in the menu bar or the tray.** Close the window and it keeps watching. It can open at login.
- **Sides are named by their volumes**, the way the system names them: *MacOSx* and *9100PRO* on a Mac, *C:* and *T:* on Windows, the mount point on Linux. No "this Mac" or "the drive" where two sides are compared.
- English and Russian (it follows your system language), dark and light themes. The look is borrowed from [JuiceDownloader](https://github.com/kreal-dev/JuiceDownloader), and so is the way it is built: a native app per system over one set of rules.

## How it decides

| On the computer | On the drive | What happens |
|:--|:--|:--|
| file | missing | copied to the drive |
| file, newer by more than 2 s | older | copied over it |
| file, same time (±2 s), other size | file | the computer's copy wins |
| file | same bytes, another time | not copied; the drive's copy gets the computer's time back |
| file | newer by more than 2 s, other bytes | left alone, listed as *newer on drive* |
| missing | file | left alone, listed as *newer on drive* |
| deleted | file | the drive keeps it |

In a folder set to **Mirror**, the side it mirrors from wins every row: a newer or different file on the other side is replaced, and a file the source lacks goes to the other side's Trash.

Never copied: `.DS_Store`, `._*` files, `.Trash`, `.Spotlight-V100`, `.fseventsd`, symbolic links and junctions (exFAT and FAT drives cannot store them), cloud files that are not downloaded to the computer (iCloud, OneDrive), and whatever you list under *Never copy* (by default `node_modules`, `.venv`, `DerivedData`, `*.nosync`).

The 2-second margin is there because exFAT and FAT keep times less precisely than APFS or NTFS, and they keep no time before 1980: an older file comes back dated 1980, and DriveSync counts the two as equal. The same rules run on all three systems and are tested on each: 47 checks in the macOS self-test, 107 tests for the Windows and Linux engine, run on Windows and Linux runners too.

## Screenshots

| macOS, light | macOS, log |
|:--:|:--:|
| <img src="docs/folders-light.png" width="440" alt="Folders, light theme"> | <img src="docs/log.png" width="440" alt="Log of what was copied"> |

| Windows | Windows, Compare |
|:--:|:--:|
| <img src="docs/windows-folders.png" width="440" alt="DriveSync on Windows"> | <img src="docs/windows-compare.png" width="440" alt="Compare on Windows: Like drive, Like Drive D"> |

| Linux | Linux, Compare |
|:--:|:--:|
| <img src="docs/linux-folders.png" width="440" alt="DriveSync on Linux"> | <img src="docs/linux-compare.png" width="440" alt="Compare on Linux: only on the drive, different, Like the Drive, Like This Computer"> |

<p align="center">
  <img src="docs/settings.png" width="700" alt="Settings: the drive, where folders are offered from, sync, the settings file">
</p>

## Download

Packages are on the [Releases](https://github.com/kreal-dev/DriveSync/releases) page. None needs anything installed first. They are not signed yet:

| System | File | First launch |
|:--|:--|:--|
| macOS 13 or later, Apple silicon and Intel | `DriveSync-macOS-v<version>.dmg` | Drag DriveSync onto Applications, then double-click **Allow DriveSync to open**: it clears the quarantine flag macOS puts on downloaded apps. |
| Windows 10 and 11, x64 | `DriveSync-Windows-v<version>.exe` | One file, no installer. If SmartScreen stops it: **More info → Run anyway**. |
| Linux, x64 | `DriveSync-Linux-v<version>-x86_64.AppImage` | `chmod +x` the file, then run it. The tray icon needs a desktop with a system tray. |

### macOS: Full Disk Access

On first launch DriveSync asks for Full Disk Access before it copies anything. Without it macOS asks separately for Desktop, Documents, Downloads and the external drive. DriveSync puts itself in that list (switched off), and **Open Settings** goes straight to *Privacy & Security → Full Disk Access*: turn its switch on. If it is missing, drag the icon from the screen into the list. The screen closes by itself once access is on, then the first pass starts.

<p align="center">
  <img src="docs/access.png" width="600" alt="The Full Disk Access screen at first launch">
</p>

The app is signed ad hoc, so macOS ties the permission to this exact build: after installing a new version, turn the DriveSync entry off and on again. Windows and Linux need no permission.

### Where the drive is

Click **Choose Drive…** and pick a folder on the external drive; each ticked folder lands inside it under its own name (`Downloads` → `<drive>/Downloads`). That is `/Volumes/<name>` on a Mac, a drive letter such as `E:\` on Windows, and `/media/<you>/<name>` or `/run/media/<you>/<name>` on Linux. When the drive is unplugged, DriveSync waits; plug it back in and it catches up.

## Build from source

```bash
./build.sh --test         # macOS: Xcode Command Line Tools only. Installs into /Applications and opens it.
./build.sh --dmg          # also write dist/DriveSync-macOS-v<version>.dmg
```

```powershell
.\build.ps1 -Test -Exe    # Windows: .NET 10 SDK. Puts DriveSync.exe on the Desktop; -Exe also writes dist\.
```

```bash
./build-linux.sh --test   # Linux: .NET 10 SDK. Writes dist/DriveSync-Linux-v<version>-x86_64.AppImage.
dotnet test DriveSync.slnx   # the engine's tests, on any of the three systems
```

Every push to `main` builds and tests all three on GitHub Actions, starts the Windows and Linux apps on demo data to take screenshots (so a window that does not open fails the build), and publishes the packages as the release of the current version.

The macOS self-test copies a set of tricky cases between two folders in `/tmp`, in both directions, and checks every rule above:

```bash
/Applications/DriveSync.app/Contents/MacOS/DriveSync --selftest
DRIVESYNC_TEST_DRIVE=/Volumes/MyDrive /Applications/DriveSync.app/Contents/MacOS/DriveSync --selftest   # drive side on a real drive
```

## Settings file

The drive, the drives used before, the ticked folders with their places and modes, *offer folders from*, *sync automatically*, *never copy*, and the result of each folder's last pass, in the same JSON on every system (*Settings → Show File* opens it; *Export…* writes a copy without the results):

| System | Path |
|:--|:--|
| macOS | `~/Library/Application Support/DriveSync/settings.json` |
| Windows | `%APPDATA%\DriveSync\settings.json` |
| Linux | `~/.config/DriveSync/settings.json` |

`DRIVESYNC_SETTINGS=/path/to/file.json` points the app at another file.

## Project layout

```
Sources/                 macOS app (Objective-C / AppKit)
  DSSync.*               the engine: settings, copy rules, FSEvents watcher
  DSModel.*              the job queue, the drive coming and going, the log, open at login
  DSWindow.*             the window: Folders, Log, Settings, the lists of files
  DSStrings.m            English and Russian
  main.m                 menus, menu bar item, --selftest, --capture
  CC*                    the UI layer of JuiceDownloader: theme, motion, controls
src/DriveSync.Core/      the same engine in C# for Windows and Linux: rules, watcher, queue, texts
src/DriveSync/           Windows app (WPF), tray icon
LinuxApp/                Linux app (Avalonia), tray icon, AppImage packaging
tests/DriveSync.Core.Tests/  the engine's tests, the macOS self-test's cases and more
tools/icon/make_icon.m   draws the icon for all three systems
docs/architecture.md     how it works and why
docs/GLOSSARY.md         one name per thing, English and Russian
docs/UX.md               the UX review and its decisions
```

## License

[MIT](LICENSE).
