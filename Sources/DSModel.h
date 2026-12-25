// The app's state on the main thread: settings, the job queue run by DSEngine on a background queue, the FSEvents
// watcher, the drive's comings and goings, the log.
#import <Cocoa/Cocoa.h>
#import "DSSync.h"

NS_ASSUME_NONNULL_BEGIN

FOUNDATION_EXPORT NSNotificationName const DSModelDidChangeNotification;
/// Only the progress numbers moved (cheap to redraw).
FOUNDATION_EXPORT NSNotificationName const DSProgressDidChangeNotification;

typedef NS_ENUM(NSInteger, DSPage) { DSPageFolders, DSPageLog, DSPageSettings, DSPageCount };

@interface DSLogLine : NSObject
@property (nonatomic, copy) NSDate *date;
@property (nonatomic, copy) NSString *text;
/// 0 info, 1 success, 2 error.
@property (nonatomic) NSInteger level;
@end

@interface DSModel : NSObject
@property (class, nonatomic, readonly) DSModel *shared;
@property (nonatomic, readonly) DSSettings *settings;
@property (nonatomic) DSPage page;

@property (nonatomic, readonly) BOOL running;
/// The running job goes drive → Mac.
@property (nonatomic, readonly) BOOL pulling;
/// The folder being synced now, nil when idle.
@property (nonatomic, readonly, nullable) DSFolder *currentFolder;
@property (nonatomic, readonly) NSString *currentFile;
@property (nonatomic, readonly) long long doneBytes, totalBytes;
/// Folders waiting for their turn.
@property (nonatomic, readonly) NSSet<NSString *> *queuedPaths;
@property (nonatomic, readonly) NSArray<DSLogLine *> *log;
/// Copied and failed during this session of the app, for the sidebar.
@property (nonatomic, readonly) long long sessionCopied, sessionBytes;

- (void)start;
- (void)saveSettings;
/// Every ticked folder, whole.
- (void)syncAll;
- (void)syncFolder:(DSFolder *)folder;
/// A mirror pass found unusually many files to remove (most of the copy, or all of it with the source empty) and
/// left them: the app asks the user, once per folder until they start a pass themselves. `stats` has extraCount,
/// extraBytes and the first extraPaths. On yes: trashHeldExtras.
@property (nonatomic, copy, nullable) void (^confirmMassTrash)(DSFolder *folder, DSStats *stats);
/// The user's yes: a whole pass of the folder that moves the extras to the Trash however many there are.
- (void)trashHeldExtras:(DSFolder *)folder;
/// Drive → Mac for one folder: what the drive has and the Mac lacks or has older. Replaced Mac files go to the Trash.
- (void)pullFolder:(DSFolder *)folder;
/// Once: one side becomes an exact copy of the other; what the target had extra or different goes to its Trash.
- (void)makeExact:(DSFolder *)folder fromDrive:(BOOL)fromDrive;
/// The differences between the folder and its copy on the drive, without changing anything.
- (void)compare:(DSFolder *)folder done:(void (^)(DSStats *macToDrive))done;
/// Files the drive has newer, over all ticked folders.
@property (nonatomic, readonly) long long driveNewerTotal;
- (void)stop;
- (void)setFolder:(DSFolder *)folder enabled:(BOOL)enabled;
- (void)addFolder:(NSString *)path;
- (void)removeFolder:(DSFolder *)folder;
- (void)setDestination:(NSString *)path;
/// A folder's place on the drive, relative to its root; empty or nil: the root plus the folder's name.
- (void)setFolder:(DSFolder *)folder destination:(nullable NSString *)relative;
/// `path` relative to the drive's root, or nil when it is not inside it.
- (nullable NSString *)relativeDestination:(NSString *)path;
- (void)setFolder:(DSFolder *)folder mirror:(BOOL)mirror;
/// Volume names, shown wherever the two sides are told apart: the folder's ("Macintosh HD") and the drive's ("9100PRO").
+ (NSString *)volumeNameAt:(NSString *)path;
- (NSString *)sourceVolumeOf:(DSFolder *)folder;
- (NSString *)driveVolume;
/// The volume of the folder the subfolders are offered from.
- (NSString *)homeVolume;
/// Mirror one way: from this Mac to the drive, or (fromDrive) from the drive to this Mac, watched on the drive.
- (void)setFolder:(DSFolder *)folder mirror:(BOOL)mirror fromDrive:(BOOL)fromDrive;
- (void)previewMirror:(DSFolder *)folder fromDrive:(BOOL)fromDrive done:(void (^)(DSStats *stats))done;
/// What turning mirror on would do now, without doing it: extras on the drive, versions replaced.
- (void)previewMirror:(DSFolder *)folder done:(void (^)(DSStats *stats))done;
/// The folder whose subfolders are offered (Settings); the home folder by default.
- (void)setSourceRoot:(NSString *)path;
- (NSString *)sourceFolder;
- (BOOL)exportSettingsTo:(NSString *)path error:(NSError **)error;
- (BOOL)importSettingsFrom:(NSString *)path error:(NSError **)error;
/// Drives to pick from: @{ path, name, free (NSNumber), mounted (NSNumber BOOL) }, mounted first.
- (NSArray<NSDictionary *> *)drives;
- (void)setAutoSync:(BOOL)on;
- (void)setExcludedText:(NSString *)text;
- (void)clearLog;

/// What the drive offers: name, free and total bytes. NO when it is not connected.
- (BOOL)driveName:(NSString *_Nullable *_Nullable)name free:(long long *_Nullable)free total:(long long *_Nullable)total;
/// The folder's copy exists on the drive.
- (BOOL)existsOnDrive:(DSFolder *)folder;

@property (nonatomic) BOOL launchAtLogin;

/// Full Disk Access: only a process that has it can read the user's TCC database. Asking also lists DriveSync under
/// Full Disk Access in System Settings.
+ (BOOL)hasFullDiskAccess;
/// Makes macOS list DriveSync under Full Disk Access (switched off) by trying reads that access guards.
+ (void)registerForFullDiskAccess;
/// System Settings → Privacy & Security → Full Disk Access.
+ (void)openFullDiskAccessSettings;
/// Writes "Full Disk Access is on" to the log.
- (void)noteFullDiskAccess;
@end

NS_ASSUME_NONNULL_END
