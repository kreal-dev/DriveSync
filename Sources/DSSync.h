// DriveSync core: settings, the one-way copy engine (Mac → drive; nothing is deleted on the drive, except in a
// folder set to mirror, where what the Mac lacks goes to the Trash) and the FSEvents watcher. Foundation only, so --selftest exercises it without a window.
#import <Foundation/Foundation.h>
#import "CCSettings.h"

NS_ASSUME_NONNULL_BEGIN

// ───────────── settings ─────────────

@interface DSFolder : NSObject
/// Absolute source path on the Mac.
@property (nonatomic, copy) NSString *path;
@property (nonatomic) BOOL enabled;
/// Added by hand (not one of the home folders): it can be removed from the list.
@property (nonatomic) BOOL custom;
/// Where it lands, relative to the drive's root (e.g. "AppData/Roaming/Photo Organizer"); empty: the root plus the
/// folder's own name. Relative, so it follows the folder to another drive.
@property (nonatomic, copy) NSString *destination;
/// The drive's copy is made the same as the Mac's: files the Mac lacks, and drive versions that differ, go to the
/// Trash. Off: new and newer files are added and nothing is removed.
@property (nonatomic) BOOL mirror;
/// Mirror the other way: the drive's folder is the one worked in, and this Mac's copy is kept like it.
@property (nonatomic) BOOL mirrorFromDrive;
@property (nonatomic, copy, nullable) NSDate *lastSync;
/// Files copied and errors of the last pass.
@property (nonatomic) long long lastCopied;
@property (nonatomic) long long lastErrors;
/// What the drive has that this Mac lacks or has older, as of the last check: count, bytes, first paths.
@property (nonatomic) long long driveNewerCount, driveNewerBytes;
/// The files themselves (at most 200): @{ @"path": relative path, @"size": bytes, @"newer": YES when the Mac has an
/// older copy, NO when the Mac has none }.
@property (nonatomic, copy) NSArray<NSDictionary *> *driveNewerItems;
/// What went wrong in the folder's last pass (at most 50 lines).
@property (nonatomic, copy) NSArray<NSString *> *lastErrorList;
@property (nonatomic, readonly) NSString *name;
@end

@interface DSSettings : NSObject
/// The drive's folder the selected folders go into, e.g. /Volumes/Backup; empty until chosen. Never created by the app.
@property (nonatomic, copy) NSString *destinationRoot;
@property (nonatomic) BOOL autoSync;
/// Set up and started: until the first "Start Syncing", nothing is copied by itself (first launch).
@property (nonatomic) BOOL ready;
@property (nonatomic, copy) NSString *theme;
/// File and folder names never copied; "*.nosync" matches by suffix.
@property (nonatomic, copy) NSArray<NSString *> *excluded;
@property (nonatomic, strong) NSMutableArray<DSFolder *> *folders;
/// The folder whose subfolders are offered; empty: the home folder.
@property (nonatomic, copy) NSString *sourceRoot;
/// Drive roots used before, newest first, so another drive can be picked while it is unplugged.
@property (nonatomic, copy) NSArray<NSString *> *knownDrives;

/// ~/Library/Application Support/DriveSync/settings.json; DRIVESYNC_SETTINGS overrides it.
+ (NSString *)filePath;
+ (instancetype)load;
- (void)save;
/// The settings as JSON. `portable`: paths under the home folder written as "~/…", and no per-pass results — what
/// Export writes, so it can be imported on another computer.
- (NSDictionary *)jsonPortable:(BOOL)portable;
+ (instancetype)fromJSON:(NSDictionary *)json;
- (BOOL)exportTo:(NSString *)path error:(NSError **)error;
+ (nullable instancetype)importFrom:(NSString *)path error:(NSError **)error;
/// Adds the subfolders of `root` that are not in the list yet (unticked) and sorts the list.
- (void)mergeHomeFolders:(NSString *)home;
/// Offers the subfolders of a new source folder: unticked ones of the old one leave, ticked ones stay (as added by hand).
- (void)changeSourceRoot:(NSString *)root;
/// The folder whose subfolders are offered now.
- (NSString *)effectiveSourceRoot;
/// Remembers a drive root (newest first, at most 8).
- (void)rememberDrive:(NSString *)root;
/// Where a source folder lands on the drive.
- (NSString *)destinationFor:(DSFolder *)folder;
- (nullable DSFolder *)folderContaining:(NSString *)path;
/// The drive is there: the root exists and is a folder.
- (BOOL)destinationAvailable;
@end

// ───────────── engine ─────────────

@interface DSStats : NSObject
@property (nonatomic) long long scanned, copied, bytesCopied, unchanged, skippedCloud;
/// Files the target has in a newer version: left alone.
@property (nonatomic) long long targetNewer;
/// Copies with the same bytes whose times differed, given the right time.
@property (nonatomic) long long timesFixed;
/// What the pass would copy (all of it on a dry run): count, bytes, and the first paths relative to the root.
@property (nonatomic) long long plannedCount, plannedBytes;
/// Of those, how many replace a file the target has. plannedItems carry @"newer" (the target has the file),
/// @"targetNewer" (and its version is newer) and @"targetSize".
@property (nonatomic) long long replacedCount;
@property (nonatomic, strong) NSMutableArray<NSString *> *plannedPaths;
/// The same first 200 with size and kind, as DSFolder.driveNewerItems keeps them.
@property (nonatomic, strong) NSMutableArray<NSDictionary *> *plannedItems;
@property (nonatomic, strong) NSMutableArray<NSString *> *errors;
@property (nonatomic, strong) NSMutableArray<NSString *> *copiedPaths;
/// Mirror: what the target has that the source lacks (files and whole folders), moved to the Trash or, on a dry
/// run, only counted: count, bytes, first 200 paths relative to the root.
@property (nonatomic) long long extraCount, extraBytes;
@property (nonatomic, strong) NSMutableArray<NSString *> *extraPaths;
/// Mirror: the extras were left where they are because there are unusually many (see DSEngine.allowMassTrash):
/// the user is asked first.
@property (nonatomic) BOOL extrasHeld;
/// Where replaced target files went in the Trash.
@property (nonatomic, strong) NSMutableArray<NSString *> *trashedPaths;
@property (nonatomic) BOOL cancelled;
@end

/// Progress of one pass: what is being copied and how much of the plan is done.
typedef void (^DSProgress)(NSString *file, long long doneBytes, long long totalBytes);
typedef BOOL (^DSCancelled)(void);

@interface DSEngine : NSObject
/// Names never copied, on top of the built-in ones (.DS_Store, ._*, .Trash, …).
@property (nonatomic, copy) NSArray<NSString *> *excluded;
@property (nonatomic, copy, nullable) DSCancelled isCancelled;
@property (nonatomic, copy, nullable) DSProgress progress;
/// Mirror: the source wins every difference (its versions replace the target's, which go to the Trash with
/// TrashReplaced), and what the target has that the source lacks goes to the Trash too. Never with a dry run's writes.
@property (nonatomic) BOOL mirror;
/// Mirror moves extras to the Trash even when they are most of the copy. Off (the default): a pass that would
/// remove 50 files or more and over half of what the target has, or anything at all while the source folder is
/// empty, leaves them and sets DSStats.extrasHeld — a source that went away looks exactly like that.
@property (nonatomic) BOOL allowMassTrash;
/// Bytes to keep free on the target.
@property (nonatomic) long long reserveBytes;
/// Only work out what would be copied.
@property (nonatomic) BOOL dryRun;
/// Same time (±2 s) but a different size: copy anyway. On for Mac → drive; off for drive → Mac, where the Mac wins.
@property (nonatomic) BOOL sourceWinsTies;
/// A target file that gets replaced goes to the Trash first (drive → Mac: the old version stays recoverable).
@property (nonatomic) BOOL trashReplaced;
/// Same bytes, other times: give the target the source's time (Mac → drive: the drive takes the Mac's time)…
@property (nonatomic) BOOL fixTargetTimes;
/// …or the source the target's (drive → Mac pass: the source is the drive). Never set both.
@property (nonatomic) BOOL fixSourceTimes;

/// Copies what is new or newer under `source/relative` into `dest/relative`: a file the target lacks, or one whose
/// source is more than 2 s newer. A newer target is never overwritten (counted in targetNewer). Nothing is deleted.
/// Not recursive: the files of that folder only, plus its subfolders the target does not have yet (copied whole).
- (DSStats *)syncSource:(NSString *)source dest:(NSString *)dest relative:(NSString *)relative recursive:(BOOL)recursive;
- (BOOL)isExcludedName:(NSString *)name;
@end

// ───────────── watcher ─────────────

/// FSEvents over the given folders; `onChange` gets a changed folder and whether to rescan it whole. Main queue.
@interface DSWatcher : NSObject
- (instancetype)initWithPaths:(NSArray<NSString *> *)paths onChange:(void (^)(NSString *path, BOOL recursive))onChange;
- (void)stop;
@end

NSString *DSFormatBytes(double bytes);
NSString *DSAbbreviate(NSString *path);

NS_ASSUME_NONNULL_END
