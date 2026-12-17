# How DriveSync works

## The engine (`Sources/DSSync.m`)

One call does everything: `-[DSEngine syncSource:dest:relative:recursive:]`.

1. **Plan.** `fts` walks the source without following links. For each regular file it `lstat`s the target and
   decides by the table in the README: target missing → copy; source more than 2 s newer → copy; same time, other
   size → copy if `sourceWinsTies`; target more than 2 s newer → leave it and count it in `targetNewer`.
   Built-in and user exclusions are skipped by name; whole excluded folders are pruned with `FTS_SKIP`.
   iCloud files evicted from the Mac (`SF_DATALESS`) are skipped, so a pass never downloads your whole iCloud Drive.
2. **Space.** The plan's bytes plus a reserve (512 MB, or 5 % of a small drive) must fit, or nothing is copied and
   the log says why.
3. **Copy.** Each file is read and written in 4 MB chunks with `F_NOCACHE` (a 70 GB pass does not flush the page
   cache), into `.dsync-tmp-<id>` beside the target. The source's times are set with `utimes`, then `rename` puts
   it in place. A cancelled or failed copy removes its temporary file. With `trashReplaced`, a file about to be
   replaced is moved to the Trash first.
4. **Dry run.** With `dryRun` the plan is returned (`plannedCount`, `plannedBytes`, the first 200 paths) and nothing
   is written. This is how the drive → Mac check works.

`recursive:NO` is what the watcher asks for: the files of one folder, plus subfolders the target does not have yet
(copied whole, since a folder moved in arrives as one event on its parent). Subfolders the target already has get
events of their own.

Nothing in the engine deletes a file on the target.

## Watching (`DSWatcher`, `DSModel`)

An FSEvents stream over the ticked folders, latency 0.5 s, reports changed folders. The model gathers them and,
after 1.5 s without a new event, queues one non-recursive job per folder (or a recursive one when FSEvents says
`MustScanSubDirs`). Paths inside excluded names are ignored. A file still being written is copied as it is, then
again once it changes, since its modification time moves on.

Full passes run:
- at launch, when the drive is there;
- when a volume mounts and the drive folder appears (`NSWorkspaceDidMountNotification`);
- every hour while the drive stays connected;
- when a folder is ticked, and on *Sync Now*.

Jobs run one at a time on a serial queue. A whole pass of a folder already waiting absorbs the smaller jobs for it.

## Both directions

After every whole pass (and after taking files from the drive) the model runs the engine the other way, drive →
Mac, as a dry run with `sourceWinsTies = NO`. What it finds is stored on the folder (`driveNewerCount`,
`driveNewerBytes`, `driveNewerPaths`) and shown on its row. *Take* runs the same pass for real with
`trashReplaced = YES`. Files taken onto the Mac then raise FSEvents, and the next Mac → drive pass finds them equal.

The drive is never written to in the drive → Mac direction, and the Mac → drive direction never overwrites what is
newer on the drive. So a file edited on two machines is never lost: the newer copy wins only when you take it, and
the older one goes to the Trash.

## exFAT notes

- Times are kept in 10 ms steps, hence the 2-second margin.
- No time before 1 January 1980: an older file comes back dated 1980. Times before 2 January 1980 compare as equal.
- A copy's time is set only after `fsync`: a write the driver flushed later moved the time to "now", and the copy
  looked newer than the Mac's file. After the rename the time is checked and set again if it moved.
- A file that differs only in time (same size, same bytes) is never "newer" either way; the drive's copy gets the
  Mac's time back.
- No symbolic links: they are skipped.
- macOS tags every new file with `com.apple.provenance`, an extended attribute the kernel adds and nobody can
  remove; on exFAT it is stored in a `._name` file beside it. Finder copies get the same. DriveSync never copies
  the Mac's own `._` files, and ignores them on the drive.

## The interface

`Sources/CC*` is the UI layer of JuiceDownloader, unchanged: theme colours, motion curves, cards, buttons, toggles,
checks, bars. `CCSettings.h` here only declares `L()`, the translation lookup in `DSStrings.m` (keys are the Russian
text, the table gives English; the macOS language list decides, `DRIVESYNC_LANG=en|ru` overrides it).

## A folder's place, Mirror, Compare

- Each folder may have its own place on the drive (`destination`, relative to the drive's root, so it follows the
  folder to another drive); empty means the root plus the folder's name.
- Mirror (per folder) runs the same pass with `mirror`: the source wins every difference, and what the target has
  that the source lacks is collected (a missing folder is one entry) and moved to the Trash after the copies. A
  one-level pass from the watcher checks one level. A mirrored folder has no "newer on drive".
- Before Mirror is turned on, a dry run counts what would go to the Trash and the user confirms.
- Compare is one dry run of "make the drive like the Mac" with `mirror`: planned files are only on the Mac (target
  missing) or different (with which side is newer), extras are only on the drive. "Like This Mac" is that pass for
  real; "Like the Drive" is the same engine the other way (drive → Mac, mirror, the Mac's versions to the Trash).
  Both are queued jobs (`exact`), so they never run beside another pass.
- Settings export writes the same JSON with home paths as `~/…` and without per-pass results; import replaces the
  settings after a confirmation. The JSON is the same on all three systems.

## Windows and Linux (`src/DriveSync.Core`)

The same engine in C# (.NET 10), shared by the Windows app (`src/DriveSync`, WPF) and the Linux app (`LinuxApp`,
Avalonia), as in JuiceDownloader. It follows the Objective-C one rule for rule, and its tests run the macOS self-test's
cases plus more (`dotnet test DriveSync.slnx`, on any system). The differences are only where the systems differ:

- Watching: `FileSystemWatcher` per ticked folder; an event on a file queues its folder one level deep, a lost-events
  error queues the whole folder.
- The drive: polled every 3 s (there is no mount notification that works the same on Windows and Linux).
- Cloud files that are not downloaded are skipped on Windows by their attributes (Offline, RecallOnOpen,
  RecallOnDataAccess); .NET cannot see iCloud's dataless flag.
- The Trash: the Recycle Bin on Windows, the freedesktop Trash (`~/.local/share/Trash`) on Linux.
- Texts: the same keys as `Sources/DSStrings.m` (a test checks the two lists are equal); on Windows and Linux the
  sentences that name the Mac say "this computer" (`Strings/pc.json`).
- The drive's name: the volume label on Windows, the mount point's name on Linux (`/media/me/Backup` → Backup).
