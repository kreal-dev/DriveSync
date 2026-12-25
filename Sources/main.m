// DriveSync for macOS: the app delegate, the menus, the menu bar item and the command line.
//
//   --selftest         run the engine and settings checks in /tmp, print PASS/FAIL, exit 0 or 1 (no window)
//   --capture <dir>    save a PNG of every page into <dir>, quit
//   --theme <mode>     dark, light or system for this run
#import <Cocoa/Cocoa.h>
#import "CCControls.h"
#import "DSModel.h"
#import "DSWindow.h"
#include <sys/stat.h>
#include <sys/time.h>

// ═════════════════════════════ self-test ═════════════════════════════

static int gFailures = 0;
static void Check(BOOL ok, NSString *name) {
    printf("%s  %s\n", ok ? "PASS" : "FAIL", name.UTF8String);
    if (!ok) gFailures++;
}

static void Put(NSString *path, NSString *text) {
    [NSFileManager.defaultManager createDirectoryAtPath:path.stringByDeletingLastPathComponent withIntermediateDirectories:YES attributes:nil error:nil];
    [text writeToFile:path atomically:NO encoding:NSUTF8StringEncoding error:nil];
}
static NSString *Get(NSString *path) { return [NSString stringWithContentsOfFile:path encoding:NSUTF8StringEncoding error:nil]; }
static BOOL Has(NSString *path) {
    struct stat st;
    return lstat(path.fileSystemRepresentation, &st) == 0;
}
static void SetMTime(NSString *path, time_t t) {
    struct timeval tv[2] = { { t, 0 }, { t, 0 } };
    utimes(path.fileSystemRepresentation, tv);
}
static time_t MTime(NSString *path) {
    struct stat st;
    lstat(path.fileSystemRepresentation, &st);
    return st.st_mtimespec.tv_sec;
}

static int SelfTest(void) {
    setvbuf(stdout, NULL, _IOLBF, 0);
    NSFileManager *fm = NSFileManager.defaultManager;
    NSString *root = [NSTemporaryDirectory() stringByAppendingPathComponent:[NSString stringWithFormat:@"drivesync-selftest-%d", getpid()]];
    [fm removeItemAtPath:root error:nil];
    // DRIVESYNC_TEST_DRIVE puts the drive side on a real external drive (exFAT keeps times in 10 ms steps, no links).
    NSString *driveRoot = NSProcessInfo.processInfo.environment[@"DRIVESYNC_TEST_DRIVE"];
    NSString *driveSide = driveRoot.length ? [driveRoot stringByAppendingPathComponent:[NSString stringWithFormat:@".drivesync-selftest-%d", getpid()]] : root;
    NSString *src = [root stringByAppendingPathComponent:@"Mac/Downloads"], *dst = [driveSide stringByAppendingPathComponent:@"Drive/Downloads"];
    Put([src stringByAppendingPathComponent:@"a.txt"], @"one");
    Put([src stringByAppendingPathComponent:@"sub/b.txt"], @"bee");
    Put([src stringByAppendingPathComponent:@"Фото альбом/ё.txt"], @"юникод");
    Put([src stringByAppendingPathComponent:@".DS_Store"], @"x");
    Put([src stringByAppendingPathComponent:@"._a.txt"], @"x");
    Put([src stringByAppendingPathComponent:@"node_modules/pkg/index.js"], @"x");
    Put([src stringByAppendingPathComponent:@"app.nosync/big.bin"], @"x");
    [fm createSymbolicLinkAtPath:[src stringByAppendingPathComponent:@"link"] withDestinationPath:@"/etc" error:nil];
    Put([dst stringByAppendingPathComponent:@"only-on-drive.txt"], @"keep me");

    DSEngine *engine = [DSEngine new];
    engine.excluded = @[ @"node_modules", @"*.nosync" ];
    engine.reserveBytes = 0;
    DSStats *s = [engine syncSource:src dest:dst relative:@"" recursive:YES];
    Check(s.copied == 3 && s.errors.count == 0, [NSString stringWithFormat:@"first pass copies the 3 real files (copied %lld, errors %lu)", s.copied, (unsigned long)s.errors.count]);
    Check([Get([dst stringByAppendingPathComponent:@"a.txt"]) isEqualToString:@"one"], @"a.txt content on the drive");
    Check([Get([dst stringByAppendingPathComponent:@"sub/b.txt"]) isEqualToString:@"bee"], @"new subfolder copied");
    Check([Get([dst stringByAppendingPathComponent:@"Фото альбом/ё.txt"]) isEqualToString:@"юникод"], @"unicode names");
    // On exFAT macOS itself writes ._a.txt for com.apple.provenance, which the kernel puts on new files and nobody can
    // remove (Finder copies get one too): binary, never the Mac's "x".
    Check(![Get([dst stringByAppendingPathComponent:@".DS_Store"]) isEqualToString:@"x"] && ![Get([dst stringByAppendingPathComponent:@"._a.txt"]) isEqualToString:@"x"],
          @".DS_Store and ._ files of the Mac are not copied");
    Check(!Has([dst stringByAppendingPathComponent:@"node_modules"]) && !Has([dst stringByAppendingPathComponent:@"app.nosync"]), @"excluded names and *.nosync skipped");
    Check(!Has([dst stringByAppendingPathComponent:@"link"]), @"symlinks skipped");
    Check([Get([dst stringByAppendingPathComponent:@"only-on-drive.txt"]) isEqualToString:@"keep me"], @"files only on the drive are kept");
    Check(llabs((long long)MTime([dst stringByAppendingPathComponent:@"a.txt"]) - (long long)MTime([src stringByAppendingPathComponent:@"a.txt"])) <= 1, @"copy keeps the modification time");

    s = [engine syncSource:src dest:dst relative:@"" recursive:YES];
    Check(s.copied == 0 && s.unchanged == 3, [NSString stringWithFormat:@"second pass copies nothing (copied %lld, unchanged %lld)", s.copied, s.unchanged]);

    Put([src stringByAppendingPathComponent:@"a.txt"], @"one, longer");
    s = [engine syncSource:src dest:dst relative:@"" recursive:YES];
    Check(s.copied == 1 && [Get([dst stringByAppendingPathComponent:@"a.txt"]) isEqualToString:@"one, longer"], @"changed size → copied again");

    NSString *b = [src stringByAppendingPathComponent:@"sub/b.txt"];
    Put(b, @"BEE");
    SetMTime(b, MTime(b) + 100);
    s = [engine syncSource:src dest:dst relative:@"" recursive:YES];
    Check(s.copied == 1 && [Get([dst stringByAppendingPathComponent:@"sub/b.txt"]) isEqualToString:@"BEE"], @"same size, newer time → copied again");

    // What the watcher asks for: one folder level, new subfolders whole.
    Put([src stringByAppendingPathComponent:@"sub/c.txt"], @"see");
    Put([src stringByAppendingPathComponent:@"fresh/deep/d.txt"], @"dee");
    s = [engine syncSource:src dest:dst relative:@"" recursive:NO];
    Check(!Has([dst stringByAppendingPathComponent:@"sub/c.txt"]), @"one level: an existing subfolder waits for its own event");
    Check([Get([dst stringByAppendingPathComponent:@"fresh/deep/d.txt"]) isEqualToString:@"dee"], @"one level: a new subfolder is copied whole");
    s = [engine syncSource:src dest:dst relative:@"sub" recursive:NO];
    Check(s.copied == 1 && Has([dst stringByAppendingPathComponent:@"sub/c.txt"]), @"event for sub/ copies sub/c.txt");
    s = [engine syncSource:src dest:dst relative:@"gone/away" recursive:NO];
    Check(s.errors.count == 0, @"a folder deleted before its event is not an error");

    Put([src stringByAppendingPathComponent:@"e.txt"], @"eee");
    engine.isCancelled = ^BOOL { return YES; };
    s = [engine syncSource:src dest:dst relative:@"" recursive:YES];
    Check(s.cancelled && s.copied == 0 && !Has([dst stringByAppendingPathComponent:@"e.txt"]), @"stop copies nothing more");
    engine.isCancelled = nil;

    engine.reserveBytes = LLONG_MAX / 2;
    s = [engine syncSource:src dest:dst relative:@"" recursive:YES];
    Check(s.copied == 0 && s.errors.count == 1, @"not enough space → error, nothing copied");
    engine.reserveBytes = 0;

    // ── the drive changed too ──
    NSString *macA = [src stringByAppendingPathComponent:@"a.txt"], *driveA = [dst stringByAppendingPathComponent:@"a.txt"];
    Put(driveA, @"edited on the drive");
    SetMTime(driveA, MTime(macA) + 600);
    s = [engine syncSource:src dest:dst relative:@"" recursive:YES];
    Check(s.targetNewer == 1 && [Get(driveA) isEqualToString:@"edited on the drive"], @"a newer file on the drive is never overwritten");
    Put([dst stringByAppendingPathComponent:@"from-windows/w.txt"], @"made elsewhere");
    DSEngine *back = [DSEngine new];
    back.reserveBytes = 0;
    back.sourceWinsTies = NO;
    back.dryRun = YES;
    s = [back syncSource:dst dest:src relative:@"" recursive:YES];
    NSSet *planned = [NSSet setWithArray:s.plannedPaths];
    Check(s.copied == 0 && [planned containsObject:@"a.txt"] && [planned containsObject:@"from-windows/w.txt"] &&
          [planned containsObject:@"only-on-drive.txt"] && s.plannedCount == 3,
          [NSString stringWithFormat:@"drive check lists what is newer or only on the drive: %@", [s.plannedPaths componentsJoinedByString:@", "]]);
    Check(!Has([src stringByAppendingPathComponent:@"from-windows"]), @"the check copies nothing");
    back.dryRun = NO;
    back.trashReplaced = YES;
    NSString *trashName = [NSString stringWithFormat:@"drivesync-selftest-%d.txt", getpid()];
    NSString *macOld = [src stringByAppendingPathComponent:trashName], *driveNew = [dst stringByAppendingPathComponent:trashName];
    Put(macOld, @"old on the Mac");
    SetMTime(macOld, MTime(macA) - 600);
    Put(driveNew, @"new on the drive");
    s = [back syncSource:dst dest:src relative:@"" recursive:YES];
    NSString *trashed = nil;
    for (NSString *t in s.trashedPaths)
        if ([t.lastPathComponent hasPrefix:@"drivesync-selftest-"]) trashed = t;
    Check(s.copied == 4 && [Get(macA) isEqualToString:@"edited on the drive"] && [Get(macOld) isEqualToString:@"new on the drive"] &&
          [Get([src stringByAppendingPathComponent:@"from-windows/w.txt"]) isEqualToString:@"made elsewhere"],
          [NSString stringWithFormat:@"taking from the drive brings the newer and missing files (copied %lld)", s.copied]);
    Check(s.trashedPaths.count == 2 && trashed && [Get(trashed) isEqualToString:@"old on the Mac"], @"the Mac's old versions went to the Trash");
    for (NSString *t in s.trashedPaths) [fm removeItemAtPath:t error:nil];  // the test's own files only
    back.dryRun = YES;
    s = [back syncSource:dst dest:src relative:@"" recursive:YES];
    Check(s.plannedCount == 0, @"after taking, the drive has nothing newer");
    s = [engine syncSource:src dest:dst relative:@"" recursive:YES];
    Check(s.copied == 0 && s.targetNewer == 0, @"and nothing goes back the other way");

    s = [engine syncSource:src dest:[src stringByAppendingPathComponent:@"backup"] relative:@"" recursive:YES];
    Check(s.copied == 0 && s.errors.count == 1 && !Has([src stringByAppendingPathComponent:@"backup"]), @"a drive folder inside the source is refused");

    // ── times that lie: a copy that lost its time, and times older than exFAT can keep ──
    NSString *lost = [src stringByAppendingPathComponent:@"times/2013.jpg"], *lostCopy = [dst stringByAppendingPathComponent:@"times/2013.jpg"];
    Put(lost, @"same bytes");
    Put(lostCopy, @"same bytes");
    SetMTime(lost, 1376094728);
    SetMTime(lostCopy, 1797543241);
    NSString *old = [src stringByAppendingPathComponent:@"times/1970.jpg"], *oldCopy = [dst stringByAppendingPathComponent:@"times/1970.jpg"];
    Put(old, @"from 1970");
    Put(oldCopy, @"from 1970");
    SetMTime(old, 0);
    SetMTime(oldCopy, 315529200);
    NSString *edited = [src stringByAppendingPathComponent:@"times/edited.txt"], *editedCopy = [dst stringByAppendingPathComponent:@"times/edited.txt"];
    Put(edited, @"version A");
    Put(editedCopy, @"version B");
    SetMTime(edited, 1376094728);
    SetMTime(editedCopy, 1797543241);
    DSEngine *check = [DSEngine new];
    check.reserveBytes = 0;
    check.sourceWinsTies = NO;
    check.dryRun = YES;
    s = [check syncSource:[dst stringByAppendingPathComponent:@"times"] dest:[src stringByAppendingPathComponent:@"times"] relative:@"" recursive:YES];
    Check(s.plannedCount == 1 && [s.plannedPaths.firstObject isEqualToString:@"edited.txt"],
          [NSString stringWithFormat:@"newer on drive leaves out same bytes with another time and pre-1980 times: %@", [s.plannedPaths componentsJoinedByString:@", "]]);
    DSEngine *fix = [DSEngine new];
    fix.reserveBytes = 0;
    fix.fixTargetTimes = YES;
    s = [fix syncSource:[src stringByAppendingPathComponent:@"times"] dest:[dst stringByAppendingPathComponent:@"times"] relative:@"" recursive:YES];
    Check(s.copied == 0 && s.timesFixed == 1 && MTime(lostCopy) == 1376094728 && s.targetNewer == 1 && [Get(editedCopy) isEqualToString:@"version B"],
          [NSString stringWithFormat:@"a copy that lost its time gets the Mac's time back, a real edit stays (fixed %lld, newer %lld)", s.timesFixed, s.targetNewer]);
    [fm removeItemAtPath:[src stringByAppendingPathComponent:@"times"] error:nil];
    [fm removeItemAtPath:[dst stringByAppendingPathComponent:@"times"] error:nil];

    // ── mirror: the drive's copy becomes the Mac's, what goes is kept in the Trash ──
    NSString *mSrc = [root stringByAppendingPathComponent:@"Mac/PhotoOrganizer"], *mDst = [root stringByAppendingPathComponent:@"Drive/AppData/Roaming/Photo Organizer"];
    Put([mSrc stringByAppendingPathComponent:@"library.db"], @"new database");
    Put([mSrc stringByAppendingPathComponent:@"thumbs/1.jpg"], @"thumb");
    Put([mDst stringByAppendingPathComponent:@"library.db"], @"old database, other");
    SetMTime([mDst stringByAppendingPathComponent:@"library.db"], MTime([mSrc stringByAppendingPathComponent:@"library.db"]) + 3600);
    Put([mDst stringByAppendingPathComponent:@"stale.log"], @"from before");
    Put([mDst stringByAppendingPathComponent:@"old cache/x.bin"], @"x");
    Put([mDst stringByAppendingPathComponent:@"old cache/y.bin"], @"y");
    DSEngine *mirror = [DSEngine new];
    mirror.reserveBytes = 0;
    mirror.mirror = YES;
    mirror.trashReplaced = YES;
    mirror.dryRun = YES;
    s = [mirror syncSource:mSrc dest:mDst relative:@"" recursive:YES];
    NSSet *extras = [NSSet setWithArray:s.extraPaths];
    Check(s.extraCount == 3 && [extras isEqualToSet:[NSSet setWithArray:@[ @"stale.log", @"old cache/" ]]] && s.replacedCount == 1 &&
          [Get([mDst stringByAppendingPathComponent:@"stale.log"]) isEqualToString:@"from before"],
          [NSString stringWithFormat:@"mirror preview counts extras (%lld: %@) and replacements (%lld), touches nothing", s.extraCount,
           [s.extraPaths componentsJoinedByString:@", "], s.replacedCount]);
    mirror.dryRun = NO;
    s = [mirror syncSource:mSrc dest:mDst relative:@"" recursive:YES];
    NSArray *left = [[fm subpathsAtPath:mDst] filteredArrayUsingPredicate:[NSPredicate predicateWithFormat:@"NOT (lastPathComponent BEGINSWITH '._')"]];
    Check([[NSSet setWithArray:left] isEqualToSet:[NSSet setWithArray:@[ @"library.db", @"thumbs", @"thumbs/1.jpg" ]]] &&
          [Get([mDst stringByAppendingPathComponent:@"library.db"]) isEqualToString:@"new database"] && s.trashedPaths.count == 3,
          [NSString stringWithFormat:@"mirror leaves exactly the Mac's files, the rest in the Trash (%@; trashed %lu)",
           [left componentsJoinedByString:@", "], (unsigned long)s.trashedPaths.count]);
    for (NSString *t in s.trashedPaths) [fm removeItemAtPath:t error:nil];  // the test's own files only
    Put([mSrc stringByAppendingPathComponent:@"later.txt"], @"later");
    [fm removeItemAtPath:[mSrc stringByAppendingPathComponent:@"thumbs"] error:nil];
    s = [mirror syncSource:mSrc dest:mDst relative:@"" recursive:NO];
    Check(Has([mDst stringByAppendingPathComponent:@"later.txt"]) && !Has([mDst stringByAppendingPathComponent:@"thumbs"]) && s.trashedPaths.count == 1,
          @"one level, as the watcher asks: a folder deleted on the Mac leaves the mirror");
    for (NSString *t in s.trashedPaths) [fm removeItemAtPath:t error:nil];

    // ── mirror never takes "cannot tell" for "gone" ──
    NSString *gSrc = [root stringByAppendingPathComponent:@"Mac/Guard"], *gDst = [root stringByAppendingPathComponent:@"Drive/Guard"];
    Put([gSrc stringByAppendingPathComponent:@"keep.txt"], @"keep");
    Put([gSrc stringByAppendingPathComponent:@"locked/in.txt"], @"in");
    Put([gSrc stringByAppendingPathComponent:@"locked/deep/er.txt"], @"deeper");
    DSEngine *guard = [DSEngine new];
    guard.reserveBytes = 0;
    guard.mirror = YES;
    guard.trashReplaced = YES;
    [guard syncSource:gSrc dest:gDst relative:@"" recursive:YES];
    Put([gDst stringByAppendingPathComponent:@"stale.txt"], @"extra");
    // The source answers "permission denied" for everything in one folder: an error, not an absence.
    chmod([gSrc stringByAppendingPathComponent:@"locked"].fileSystemRepresentation, 0);
    s = [guard syncSource:gSrc dest:gDst relative:@"" recursive:YES];
    chmod([gSrc stringByAppendingPathComponent:@"locked"].fileSystemRepresentation, 0755);
    Check(Has([gDst stringByAppendingPathComponent:@"locked/in.txt"]) && Has([gDst stringByAppendingPathComponent:@"locked/deep/er.txt"]) &&
          !Has([gDst stringByAppendingPathComponent:@"stale.txt"]) && s.trashedPaths.count == 1 && s.errors.count,
          [NSString stringWithFormat:@"mirror: a source folder that cannot be read keeps its copy; a real extra still goes (trashed %lu, errors %lu)",
           (unsigned long)s.trashedPaths.count, (unsigned long)s.errors.count]);
    for (NSString *t in s.trashedPaths) [fm removeItemAtPath:t error:nil];
    // The source goes away while the pass runs and an empty folder sits at its path (a drive pulled out).
    Put([gDst stringByAppendingPathComponent:@"stale.txt"], @"extra");
    NSString *gAway = [root stringByAppendingPathComponent:@"Mac/Guard-away"];
    __block BOOL pulled = NO;
    guard.isCancelled = ^BOOL {
        if (!pulled) {
            pulled = YES;
            [fm moveItemAtPath:gSrc toPath:gAway error:nil];
            [fm createDirectoryAtPath:gSrc withIntermediateDirectories:YES attributes:nil error:nil];
        }
        return NO;
    };
    s = [guard syncSource:gSrc dest:gDst relative:@"" recursive:YES];
    Check(pulled && Has([gDst stringByAppendingPathComponent:@"keep.txt"]) && Has([gDst stringByAppendingPathComponent:@"locked/in.txt"]) &&
          Has([gDst stringByAppendingPathComponent:@"stale.txt"]) && !s.trashedPaths.count && s.errors.count,
          [NSString stringWithFormat:@"mirror: the source replaced by an empty folder mid-pass — nothing goes to the Trash (trashed %lu, extras seen %lld)",
           (unsigned long)s.trashedPaths.count, s.extraCount]);
    // …and the same once it is noticed only at the moment of moving things to the Trash.
    [fm removeItemAtPath:gSrc error:nil];
    [fm moveItemAtPath:gAway toPath:gSrc error:nil];
    __block int asked = 0;
    guard.isCancelled = ^BOOL {
        // The plan asks once (nothing scanned yet); the next question comes from the loop that moves extras away.
        if (++asked == 3) [fm moveItemAtPath:gSrc toPath:gAway error:nil];
        return NO;
    };
    s = [guard syncSource:gSrc dest:gDst relative:@"" recursive:YES];
    Check(asked >= 3 && Has([gDst stringByAppendingPathComponent:@"stale.txt"]) && Has([gDst stringByAppendingPathComponent:@"keep.txt"]) && !s.trashedPaths.count &&
          s.errors.count, [NSString stringWithFormat:@"mirror: the source gone at the moment of trashing — nothing goes (asked %d, trashed %lu)", asked,
                           (unsigned long)s.trashedPaths.count]);
    [fm moveItemAtPath:gAway toPath:gSrc error:nil];
    guard.isCancelled = nil;
    // An empty source folder with a full copy: held for the user, unless they said yes.
    NSString *hSrc = [root stringByAppendingPathComponent:@"Mac/Held"], *hDst = [root stringByAppendingPathComponent:@"Drive/Held"];
    [fm createDirectoryAtPath:hSrc withIntermediateDirectories:YES attributes:nil error:nil];
    Put([hDst stringByAppendingPathComponent:@"one.txt"], @"1");
    Put([hDst stringByAppendingPathComponent:@"two/2.txt"], @"2");
    s = [guard syncSource:hSrc dest:hDst relative:@"" recursive:YES];
    Check(s.extrasHeld && s.extraCount == 2 && !s.trashedPaths.count && Has([hDst stringByAppendingPathComponent:@"one.txt"]) &&
          Has([hDst stringByAppendingPathComponent:@"two/2.txt"]), @"mirror: an empty source does not empty the copy by itself (held for the user)");
    // Most of a big copy going at once is held too; a few files of many are not.
    Put([hSrc stringByAppendingPathComponent:@"stay.txt"], @"stay");
    for (int i = 0; i < 60; i++) Put([hDst stringByAppendingPathComponent:[NSString stringWithFormat:@"many/%02d.txt", i]], @"m");
    s = [guard syncSource:hSrc dest:hDst relative:@"" recursive:YES];
    Check(s.extrasHeld && s.copied == 1 && s.extraCount == 62 && !s.trashedPaths.count && Has([hDst stringByAppendingPathComponent:@"many/59.txt"]),
          [NSString stringWithFormat:@"mirror: 62 extras against 1 kept file are held, the copying is still done (extras %lld)", s.extraCount]);
    guard.allowMassTrash = YES;
    s = [guard syncSource:hSrc dest:hDst relative:@"" recursive:YES];
    Check(!s.extrasHeld && s.trashedPaths.count == 3 && !Has([hDst stringByAppendingPathComponent:@"many"]) && Has([hDst stringByAppendingPathComponent:@"stay.txt"]),
          [NSString stringWithFormat:@"mirror: after the user's yes the extras go to the Trash (trashed %lu)", (unsigned long)s.trashedPaths.count]);
    for (NSString *t in s.trashedPaths) [fm removeItemAtPath:t error:nil];

    // ── exact copy the other way: the Mac's folder becomes the drive's ──
    NSString *eMac = [root stringByAppendingPathComponent:@"Mac/Exact"], *eDrive = [root stringByAppendingPathComponent:@"Drive/Exact"];
    Put([eMac stringByAppendingPathComponent:@"only-mac.txt"], @"mac");
    Put([eMac stringByAppendingPathComponent:@"both.txt"], @"mac version, longer");
    Put([eDrive stringByAppendingPathComponent:@"both.txt"], @"drive version");
    SetMTime([eDrive stringByAppendingPathComponent:@"both.txt"], MTime([eMac stringByAppendingPathComponent:@"both.txt"]) + 3600);
    Put([eDrive stringByAppendingPathComponent:@"only-drive/x.txt"], @"drive");
    DSEngine *look = [DSEngine new];
    look.reserveBytes = 0;
    look.mirror = YES;
    look.dryRun = YES;
    s = [look syncSource:eMac dest:eDrive relative:@"" recursive:YES];
    NSDictionary *bothItem = nil, *onlyItem = nil;
    for (NSDictionary *i in s.plannedItems) {
        if ([i[@"path"] isEqualToString:@"both.txt"]) bothItem = i;
        if ([i[@"path"] isEqualToString:@"only-mac.txt"]) onlyItem = i;
    }
    Check(s.plannedCount == 2 && s.replacedCount == 1 && s.extraCount == 1 && [bothItem[@"targetNewer"] boolValue] && [bothItem[@"newer"] boolValue] &&
          ![onlyItem[@"newer"] boolValue] && [bothItem[@"targetSize"] longLongValue] == 13,
          @"compare: only on the Mac, only on the drive, and which side is newer where both differ");
    DSEngine *exact = [DSEngine new];
    exact.reserveBytes = 0;
    exact.mirror = YES;
    exact.trashReplaced = YES;
    exact.sourceWinsTies = NO;
    s = [exact syncSource:eDrive dest:eMac relative:@"" recursive:YES];
    NSArray *macLeft = [[fm subpathsAtPath:eMac] filteredArrayUsingPredicate:[NSPredicate predicateWithFormat:@"NOT (lastPathComponent BEGINSWITH '._')"]];
    Check([[NSSet setWithArray:macLeft] isEqualToSet:[NSSet setWithArray:@[ @"both.txt", @"only-drive", @"only-drive/x.txt" ]]] &&
          [Get([eMac stringByAppendingPathComponent:@"both.txt"]) isEqualToString:@"drive version"] && s.trashedPaths.count == 2,
          [NSString stringWithFormat:@"like the drive: the Mac's folder becomes the drive's, its own versions in the Trash (%@; trashed %lu)",
           [macLeft componentsJoinedByString:@", "], (unsigned long)s.trashedPaths.count]);
    for (NSString *t in s.trashedPaths) [fm removeItemAtPath:t error:nil];

    NSArray *leftovers = [[fm subpathsAtPath:dst] filteredArrayUsingPredicate:[NSPredicate predicateWithFormat:@"lastPathComponent BEGINSWITH '.dsync-tmp-'"]];
    Check(leftovers.count == 0, @"no temporary files left on the drive");

    // ── settings ──
    NSString *home = [root stringByAppendingPathComponent:@"home"];
    for (NSString *d in @[ @"Downloads", @"Documents", @"Library", @"Applications", @"Public", @".hidden", @"video edit" ])
        [fm createDirectoryAtPath:[home stringByAppendingPathComponent:d] withIntermediateDirectories:YES attributes:nil error:nil];
    [fm createSymbolicLinkAtPath:[home stringByAppendingPathComponent:@"linked"] withDestinationPath:@"/tmp" error:nil];
    Put([home stringByAppendingPathComponent:@"file.txt"], @"x");
    setenv("DRIVESYNC_SETTINGS", [root stringByAppendingPathComponent:@"settings.json"].fileSystemRepresentation, 1);
    DSSettings *settings = [DSSettings load];
    [settings mergeHomeFolders:home];
    NSArray *names = [settings.folders valueForKey:@"name"];
    Check([names isEqualToArray:@[ @"Documents", @"Downloads", @"video edit" ]], [NSString stringWithFormat:@"home folders without Library, Applications, Public, hidden, links, files: %@", [names componentsJoinedByString:@", "]]);
    settings.folders[1].enabled = YES;
    settings.destinationRoot = [root stringByAppendingPathComponent:@"Drive"];
    [fm createDirectoryAtPath:settings.destinationRoot withIntermediateDirectories:YES attributes:nil error:nil];
    [settings save];
    DSSettings *again = [DSSettings load];
    [again mergeHomeFolders:home];
    Check(again.folders.count == 3 && !again.folders[0].enabled && again.folders[1].enabled && [again.destinationRoot isEqualToString:settings.destinationRoot],
          @"ticks and destination are remembered");
    Check([[again destinationFor:again.folders[2]] isEqualToString:[root stringByAppendingPathComponent:@"Drive/video edit"]], @"folder lands under the drive root with its own name");
    Check([again destinationAvailable], @"existing root counts as connected");
    again.destinationRoot = @"/Volumes/drivesync-no-such-drive";
    Check(![again destinationAvailable], @"missing root counts as not connected");

    // ── the list follows the home folder ──
    [fm createDirectoryAtPath:[home stringByAppendingPathComponent:@"Gone Soon"] withIntermediateDirectories:YES attributes:nil error:nil];
    [fm createDirectoryAtPath:[home stringByAppendingPathComponent:@"Ticked Gone"] withIntermediateDirectories:YES attributes:nil error:nil];
    DSSettings *live = [DSSettings new];
    [live mergeHomeFolders:home];
    for (DSFolder *f in live.folders) if ([f.name isEqualToString:@"Ticked Gone"]) f.enabled = YES;
    [fm removeItemAtPath:[home stringByAppendingPathComponent:@"Gone Soon"] error:nil];
    [fm removeItemAtPath:[home stringByAppendingPathComponent:@"Ticked Gone"] error:nil];
    [fm createDirectoryAtPath:[home stringByAppendingPathComponent:@"New Here"] withIntermediateDirectories:YES attributes:nil error:nil];
    [live mergeHomeFolders:home];
    NSArray *liveNames = [live.folders valueForKey:@"name"];
    Check(![liveNames containsObject:@"Gone Soon"] && [liveNames containsObject:@"Ticked Gone"] && [liveNames containsObject:@"New Here"],
          [NSString stringWithFormat:@"the list follows the home folder: gone unticked leave, gone ticked stay, new appear (%@)", [liveNames componentsJoinedByString:@", "]]);
    [fm removeItemAtPath:[home stringByAppendingPathComponent:@"New Here"] error:nil];

    // ── first launch: nothing runs until "Start Syncing" ──
    Check(![DSSettings fromJSON:@{}].ready, @"new settings are not started: the first launch copies nothing by itself");
    Check([DSSettings fromJSON:@{ @"destinationRoot": @"/Volumes/X", @"folders": @[ @{ @"path": @"/tmp/a", @"enabled": @YES } ] }].ready,
          @"settings from before (a drive and a ticked folder) count as started");
    Check(![DSSettings fromJSON:@{ @"destinationRoot": @"/Volumes/X", @"ready": @NO, @"folders": @[ @{ @"path": @"/tmp/a", @"enabled": @YES } ] }].ready,
          @"a saved \"not started\" stays");

    // ── a folder's own place, another source folder, export and import ──
    again.destinationRoot = settings.destinationRoot;
    DSFolder *po = [DSFolder new];
    po.path = [NSHomeDirectory() stringByAppendingPathComponent:@"Library/Application Support/Photo Organizer"];
    po.custom = YES;
    po.enabled = YES;
    po.mirror = YES;
    po.destination = @"AppData/Roaming/Photo Organizer";
    [again.folders addObject:po];
    Check([[again destinationFor:po] isEqualToString:[settings.destinationRoot stringByAppendingPathComponent:@"AppData/Roaming/Photo Organizer"]],
          @"a folder's own place is under the drive's root");
    NSString *exported = [root stringByAppendingPathComponent:@"export.json"];
    NSError *error;
    Check([again exportTo:exported error:&error] && [Get(exported) containsString:@"\"~/Library/Application Support/Photo Organizer\""] &&
          ![Get(exported) containsString:@"lastSync"], @"export writes home paths as ~/ and no per-pass results");
    DSSettings *imported = [DSSettings importFrom:exported error:&error];
    DSFolder *came = nil;
    for (DSFolder *f in imported.folders) if ([f.path isEqualToString:po.path]) came = f;
    Check(came && came.mirror && came.enabled && [came.destination isEqualToString:po.destination] && imported.folders.count == again.folders.count,
          @"import brings the folders back with their places and modes");
    Put([root stringByAppendingPathComponent:@"not-settings.json"], @"{\"hello\": 1}");
    Check(![DSSettings importFrom:[root stringByAppendingPathComponent:@"not-settings.json"] error:&error] && error,
          @"a file that is not DriveSync settings is refused");
    NSString *other = [root stringByAppendingPathComponent:@"other"];
    [fm createDirectoryAtPath:[other stringByAppendingPathComponent:@"Projects"] withIntermediateDirectories:YES attributes:nil error:nil];
    again.sourceRoot = home;        // the test's home stands in for the real one
    again.folders[0].enabled = NO;  // Documents: unticked, leaves
    again.folders[1].enabled = YES; // Downloads: ticked, stays
    [again changeSourceRoot:other];
    [again mergeHomeFolders:other];
    NSArray *afterNames = [again.folders valueForKey:@"name"];
    Check(![afterNames containsObject:@"Documents"] && [afterNames containsObject:@"Downloads"] && [afterNames containsObject:@"Projects"] &&
          [again.folders[[afterNames indexOfObject:@"Downloads"]] custom],
          [NSString stringWithFormat:@"another source folder: unticked suggestions leave, ticked ones stay (%@)", [afterNames componentsJoinedByString:@", "]]);

    [fm removeItemAtPath:root error:nil];
    if (driveSide != root) [fm removeItemAtPath:driveSide error:nil];
    printf("%s: %d failed\n", gFailures ? "FAILED" : "ALL PASSED", gFailures);
    return gFailures ? 1 : 0;
}

// ═════════════════════════════ app ═════════════════════════════

@interface DSAppDelegate : NSObject <NSApplicationDelegate, NSMenuDelegate>
@end

@implementation DSAppDelegate {
    DSWindowController *_window;
    NSStatusItem *_status;
    NSMenuItem *_statusLine;
}

static NSString *Argument(NSString *name) {
    NSArray *args = NSProcessInfo.processInfo.arguments;
    NSUInteger i = [args indexOfObject:name];
    return i != NSNotFound && i + 1 < args.count ? args[i + 1] : nil;
}

static NSMenuItem *Item(NSString *title, SEL action, NSString *key) {
    return [[NSMenuItem alloc] initWithTitle:title action:action keyEquivalent:key];
}

- (void)buildMenu {
    NSMenu *bar = [NSMenu new];

    NSMenu *app = [NSMenu new];
    [app addItem:Item(L(@"О DriveSync"), @selector(orderFrontStandardAboutPanel:), @"")];
    [app addItem:NSMenuItem.separatorItem];
    [app addItem:Item(L(@"Настройки…"), @selector(showSettings:), @",")];
    [app addItem:NSMenuItem.separatorItem];
    [app addItem:Item(L(@"Скрыть DriveSync"), @selector(hide:), @"h")];
    NSMenuItem *others = Item(L(@"Скрыть остальные"), @selector(hideOtherApplications:), @"h");
    others.keyEquivalentModifierMask = NSEventModifierFlagCommand | NSEventModifierFlagOption;
    [app addItem:others];
    [app addItem:Item(L(@"Показать все"), @selector(unhideAllApplications:), @"")];
    [app addItem:NSMenuItem.separatorItem];
    [app addItem:Item(L(@"Завершить DriveSync"), @selector(terminate:), @"q")];
    NSMenuItem *appItem = [NSMenuItem new];
    appItem.submenu = app;
    [bar addItem:appItem];

    NSMenu *file = [[NSMenu alloc] initWithTitle:L(@"Синхронизация")];
    [file addItem:Item(L(@"Синхронизировать сейчас"), @selector(syncNow:), @"r")];
    [file addItem:Item(L(@"Остановить"), @selector(stopSync:), @".")];
    [file addItem:NSMenuItem.separatorItem];
    [file addItem:Item(L(@"Добавить папку…"), @selector(addFolder:), @"o")];
    [file addItem:Item(L(@"Выбрать диск…"), @selector(chooseDrive:), @"")];
    [file addItem:Item(L(@"Открыть диск в Finder"), @selector(revealDrive:), @"")];
    [file addItem:Item(L(@"Полный доступ к диску…"), @selector(fullDiskAccess:), @"")];
    [file addItem:NSMenuItem.separatorItem];
    [file addItem:Item(L(@"Экспорт настроек…"), @selector(exportSettings:), @"")];
    [file addItem:Item(L(@"Импорт настроек…"), @selector(importSettings:), @"")];
    [file addItem:NSMenuItem.separatorItem];
    [file addItem:Item(L(@"Закрыть окно"), @selector(performClose:), @"w")];
    NSMenuItem *fileItem = [NSMenuItem new];
    fileItem.submenu = file;
    [bar addItem:fileItem];

    NSMenu *edit = [[NSMenu alloc] initWithTitle:L(@"Правка")];
    [edit addItem:Item(L(@"Отменить"), @selector(undo:), @"z")];
    NSMenuItem *redo = Item(L(@"Повторить"), @selector(redo:), @"z");
    redo.keyEquivalentModifierMask = NSEventModifierFlagCommand | NSEventModifierFlagShift;
    [edit addItem:redo];
    [edit addItem:NSMenuItem.separatorItem];
    [edit addItem:Item(L(@"Вырезать"), @selector(cut:), @"x")];
    [edit addItem:Item(L(@"Копировать"), @selector(copy:), @"c")];
    [edit addItem:Item(L(@"Вставить"), @selector(paste:), @"v")];
    [edit addItem:Item(L(@"Выбрать все"), @selector(selectAll:), @"a")];
    NSMenuItem *editItem = [NSMenuItem new];
    editItem.submenu = edit;
    [bar addItem:editItem];

    NSMenu *view = [[NSMenu alloc] initWithTitle:L(@"Вид")];
    NSArray *pages = @[ L(@"Папки"), L(@"Журнал"), L(@"Настройки") ];
    for (NSInteger i = 0; i < DSPageCount; i++) {
        NSMenuItem *item = Item(pages[i], @selector(showPageItem:), [NSString stringWithFormat:@"%ld", (long)i + 1]);
        item.tag = i;
        [view addItem:item];
    }
    NSMenuItem *viewItem = [NSMenuItem new];
    viewItem.submenu = view;
    [bar addItem:viewItem];

    NSMenu *window = [[NSMenu alloc] initWithTitle:L(@"Окно")];
    [window addItem:Item(L(@"Свернуть"), @selector(performMiniaturize:), @"m")];
    [window addItem:Item(L(@"Окно DriveSync"), @selector(showMain:), @"0")];
    NSMenuItem *windowItem = [NSMenuItem new];
    windowItem.submenu = window;
    [bar addItem:windowItem];
    NSApp.windowsMenu = window;

    NSApp.mainMenu = bar;
}

- (void)buildStatusItem {
    _status = [NSStatusBar.systemStatusBar statusItemWithLength:NSVariableStatusItemLength];
    _status.behavior = NSStatusItemBehaviorRemovalAllowed;
    NSMenu *menu = [NSMenu new];
    menu.delegate = self;
    _statusLine = Item(@"", nil, @"");
    _statusLine.enabled = NO;
    [menu addItem:_statusLine];
    [menu addItem:NSMenuItem.separatorItem];
    [menu addItem:Item(L(@"Синхронизировать сейчас"), @selector(syncNow:), @"")];
    [menu addItem:Item(L(@"Остановить"), @selector(stopSync:), @"")];
    [menu addItem:NSMenuItem.separatorItem];
    [menu addItem:Item(L(@"Открыть DriveSync"), @selector(showMain:), @"")];
    [menu addItem:Item(L(@"Завершить"), @selector(terminate:), @"")];
    _status.menu = menu;
    [self updateStatusItem];
}

- (void)updateStatusItem {
    DSModel *m = DSModel.shared;
    NSString *symbol = m.running ? @"arrow.triangle.2.circlepath" : [m.settings destinationAvailable] ? @"externaldrive.fill" : @"externaldrive";
    NSImage *image = [NSImage imageWithSystemSymbolName:symbol accessibilityDescription:@"DriveSync"];
    image.template = YES;
    _status.button.image = image;
    if (m.running) _statusLine.title = [NSString stringWithFormat:L(@"Копирую: %@"), m.currentFolder.name ?: @""];
    else if (!m.settings.destinationRoot.length) _statusLine.title = L(@"Диск не выбран");
    else if (![m.settings destinationAvailable]) _statusLine.title = [NSString stringWithFormat:L(@"%@ не подключён"), m.settings.destinationRoot.lastPathComponent];
    else _statusLine.title = m.settings.autoSync ? L(@"Слежу за папками") : L(@"Готово");
}

- (void)menuNeedsUpdate:(NSMenu *)menu { [self updateStatusItem]; }

- (void)applicationDidFinishLaunching:(NSNotification *)notification {
    DSModel *m = DSModel.shared;
    NSString *theme = Argument(@"--theme") ?: m.settings.theme;
    [CCTheme applyMode:theme];
    CCSetMotionEnabled(YES);
    [self buildMenu];
    _window = [DSWindowController new];
    NSString *capture = Argument(@"--capture");
    if (!capture) [self buildStatusItem];
    [NSNotificationCenter.defaultCenter addObserverForName:DSModelDidChangeNotification object:nil queue:nil usingBlock:^(NSNotification *n) {
        [self updateStatusItem];
    }];
    [_window showWindow:nil];
    [NSApp activateIgnoringOtherApps:YES];
    if (capture) {
        // With settings of its own (a demo setup) the app runs for real before the shots; never on the user's.
        if (NSProcessInfo.processInfo.environment[@"DRIVESYNC_SETTINGS"].length) [m start];
        if ([NSProcessInfo.processInfo.arguments containsObject:@"--access"]) [_window askForFullDiskAccess:nil];
        [_window captureInto:capture];
        return;
    }
    // A mirror about to remove most of a copy asks first: a source that went away looks the same as one emptied on purpose.
    m.confirmMassTrash = ^(DSFolder *folder, DSStats *stats) {
        BOOL fromDrive = folder.mirror && folder.mirrorFromDrive;
        NSAlert *alert = [NSAlert new];
        alert.alertStyle = NSAlertStyleWarning;
        alert.messageText = [NSString stringWithFormat:L(@"Убрать в корзину %lld файлов из копии «%@»?"), stats.extraCount, folder.name];
        NSString *side = fromDrive ? [DSModel.shared sourceVolumeOf:folder] : [DSModel.shared driveVolume];
        NSString *origin = fromDrive ? [DSModel.shared.settings destinationFor:folder] : folder.path;
        alert.informativeText = [NSString stringWithFormat:L(@"Зеркало нашло на %@ %lld файлов (%@), которых нет в папке %@. Это большая часть копии — так бывает и когда исходная папка недоступна или опустела по ошибке. Пока вы не решите, копия остаётся как есть."),
                                 side, stats.extraCount, DSFormatBytes(stats.extraBytes), DSAbbreviate(origin)];
        [alert addButtonWithTitle:L(@"Оставить как есть")];
        [alert addButtonWithTitle:L(@"Убрать в корзину")];
        [NSApp activateIgnoringOtherApps:YES];
        if ([alert runModal] == NSAlertSecondButtonReturn) [DSModel.shared trashHeldExtras:folder];
    };
    // Ask for Full Disk Access first: without it macOS would ask folder by folder as the first pass reaches them.
    if ([DSModel hasFullDiskAccess]) [m start];
    else [_window askForFullDiskAccess:^{ [m start]; }];
}

- (BOOL)applicationShouldTerminateAfterLastWindowClosed:(NSApplication *)sender { return NO; }

- (BOOL)applicationShouldHandleReopen:(NSApplication *)sender hasVisibleWindows:(BOOL)flag {
    if (!flag) [_window showWindow:nil];
    return YES;
}

- (BOOL)validateMenuItem:(NSMenuItem *)item {
    DSModel *m = DSModel.shared;
    if (item.action == @selector(syncNow:)) return !m.running && [m.settings destinationAvailable];
    if (item.action == @selector(stopSync:)) return m.running || m.queuedPaths.count;
    if (item.action == @selector(revealDrive:)) return [m.settings destinationAvailable];
    if (item.action == @selector(showPageItem:)) item.state = _window.window.isVisible && m.page == item.tag ? NSControlStateValueOn : NSControlStateValueOff;
    return YES;
}

- (void)syncNow:(id)sender { [DSModel.shared syncAll]; }
- (void)stopSync:(id)sender { [DSModel.shared stop]; }
- (void)showMain:(id)sender {
    [_window showWindow:nil];
    [NSApp activateIgnoringOtherApps:YES];
}
- (void)showPageItem:(NSMenuItem *)sender {
    [self showMain:nil];
    [_window showPage:(DSPage)sender.tag];
}
- (void)showSettings:(id)sender {
    [self showMain:nil];
    [_window showPage:DSPageSettings];
}
- (void)addFolder:(id)sender {
    [self showMain:nil];
    [_window showPage:DSPageFolders];
    [_window chooseFolderToAdd];
}
- (void)chooseDrive:(id)sender {
    [self showMain:nil];
    [_window chooseDestination];
}
- (void)exportSettings:(id)sender {
    [self showMain:nil];
    [_window exportSettings];
}
- (void)importSettings:(id)sender {
    [self showMain:nil];
    [_window importSettings];
}
- (void)fullDiskAccess:(id)sender {
    if ([DSModel hasFullDiskAccess]) [DSModel openFullDiskAccessSettings];
    else [_window askForFullDiskAccess:nil];
}
- (void)revealDrive:(id)sender {
    [NSWorkspace.sharedWorkspace openURL:[NSURL fileURLWithPath:DSModel.shared.settings.destinationRoot]];
}

@end

int main(int argc, const char *argv[]) {
    @autoreleasepool {
        for (int i = 1; i < argc; i++)
            if (strcmp(argv[i], "--selftest") == 0) return SelfTest();
        // Before AppKit starts: a refused read here is what lists DriveSync under Full Disk Access (see DSModel).
        if (![DSModel hasFullDiskAccess]) [DSModel registerForFullDiskAccess];
        NSApplication *app = NSApplication.sharedApplication;
        DSAppDelegate *delegate = [DSAppDelegate new];
        app.delegate = delegate;
        [app setActivationPolicy:NSApplicationActivationPolicyRegular];
        [app run];
    }
    return 0;
}
