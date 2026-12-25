#import "DSSync.h"
#import <CoreServices/CoreServices.h>
#include <fts.h>
#include <dirent.h>
#include <sys/stat.h>
#include <sys/mount.h>
#include <sys/time.h>
#include <fcntl.h>
#include <unistd.h>

NSString *DSFormatBytes(double bytes) {
    NSArray *units = @[ L(@"Б"), L(@"КБ"), L(@"МБ"), L(@"ГБ"), L(@"ТБ") ];
    NSUInteger i = 0;
    while (bytes >= 1024 && i + 1 < units.count) { bytes /= 1024; i++; }
    if (i == 0) return [NSString stringWithFormat:@"%.0f %@", bytes, units[i]];
    return [NSString stringWithFormat:bytes < 10 ? @"%.1f %@" : @"%.0f %@", bytes, units[i]];
}

NSString *DSAbbreviate(NSString *path) {
    NSString *home = NSProcessInfo.processInfo.environment[@"DRIVESYNC_HOME"] ?: NSHomeDirectory();
    if ([path isEqualToString:home]) return @"~";
    if ([path hasPrefix:[home stringByAppendingString:@"/"]]) return [@"~" stringByAppendingString:[path substringFromIndex:home.length]];
    return path;
}

// ═════════════════════════════ settings ═════════════════════════════

@implementation DSFolder
- (instancetype)init {
    if ((self = [super init])) {
        _driveNewerItems = @[];
        _lastErrorList = @[];
        _destination = @"";
    }
    return self;
}
- (NSString *)name { return self.path.lastPathComponent; }
@end

/// The usual home folders first, in this order; then the rest by name; folders added by hand last.
static NSInteger FolderRank(DSFolder *f) {
    if (f.custom) return 100;
    NSArray *order = @[ @"Desktop", @"Documents", @"Downloads", @"Movies", @"Music", @"Pictures" ];
    NSUInteger i = [order indexOfObject:f.name];
    return i == NSNotFound ? 50 : (NSInteger)i;
}

@implementation DSSettings

+ (NSString *)filePath {
    NSString *env = NSProcessInfo.processInfo.environment[@"DRIVESYNC_SETTINGS"];
    if (env.length) return env;
    NSString *support = [NSSearchPathForDirectoriesInDomains(NSApplicationSupportDirectory, NSUserDomainMask, YES) firstObject];
    return [[support stringByAppendingPathComponent:@"DriveSync"] stringByAppendingPathComponent:@"settings.json"];
}

- (instancetype)init {
    if ((self = [super init])) {
        _destinationRoot = @"";
        _autoSync = YES;
        _theme = @"dark";
        _excluded = @[ @"node_modules", @".venv", @"DerivedData", @"*.nosync" ];
        _folders = [NSMutableArray array];
        _sourceRoot = @"";
        _knownDrives = @[];
    }
    return self;
}

+ (instancetype)load {
    NSData *data = [NSData dataWithContentsOfFile:[self filePath]];
    NSDictionary *json = data ? [NSJSONSerialization JSONObjectWithData:data options:0 error:nil] : nil;
    return [json isKindOfClass:NSDictionary.class] ? [self fromJSON:json] : [self new];
}

/// "~/x" ↔ "/Users/me/x": exported settings name home paths with "~" so they fit another user's home.
static NSString *Portable(NSString *path) {
    NSString *home = NSHomeDirectory();
    if ([path isEqualToString:home]) return @"~";
    if ([path hasPrefix:[home stringByAppendingString:@"/"]]) return [@"~" stringByAppendingString:[path substringFromIndex:home.length]];
    return path;
}
static NSString *Local(NSString *path) { return path.stringByExpandingTildeInPath; }

+ (instancetype)fromJSON:(NSDictionary *)json {
    DSSettings *s = [self new];
    if ([json[@"destinationRoot"] isKindOfClass:NSString.class]) s.destinationRoot = json[@"destinationRoot"];
    if ([json[@"autoSync"] isKindOfClass:NSNumber.class]) s.autoSync = [json[@"autoSync"] boolValue];
    if ([json[@"theme"] isKindOfClass:NSString.class]) s.theme = json[@"theme"];
    if ([json[@"excluded"] isKindOfClass:NSArray.class]) s.excluded = json[@"excluded"];
    if ([json[@"sourceRoot"] isKindOfClass:NSString.class]) s.sourceRoot = [json[@"sourceRoot"] length] ? Local(json[@"sourceRoot"]) : @"";
    if ([json[@"knownDrives"] isKindOfClass:NSArray.class]) s.knownDrives = json[@"knownDrives"];
    for (NSDictionary *d in json[@"folders"]) {
        if (![d isKindOfClass:NSDictionary.class] || ![d[@"path"] isKindOfClass:NSString.class]) continue;
        DSFolder *f = [DSFolder new];
        f.path = Local(d[@"path"]);
        f.enabled = [d[@"enabled"] boolValue];
        f.custom = [d[@"custom"] boolValue];
        f.mirror = [d[@"mirror"] boolValue];
        f.mirrorFromDrive = [d[@"mirrorFrom"] isEqual:@"drive"];
        if ([d[@"destination"] isKindOfClass:NSString.class]) f.destination = d[@"destination"];
        if ([d[@"lastSync"] isKindOfClass:NSNumber.class]) f.lastSync = [NSDate dateWithTimeIntervalSince1970:[d[@"lastSync"] doubleValue]];
        f.lastCopied = [d[@"lastCopied"] longLongValue];
        f.lastErrors = [d[@"lastErrors"] longLongValue];
        f.driveNewerCount = [d[@"driveNewerCount"] longLongValue];
        f.driveNewerBytes = [d[@"driveNewerBytes"] longLongValue];
        if ([d[@"driveNewerItems"] isKindOfClass:NSArray.class]) f.driveNewerItems = d[@"driveNewerItems"];
        if ([d[@"lastErrorList"] isKindOfClass:NSArray.class]) f.lastErrorList = d[@"lastErrorList"];
        [s.folders addObject:f];
    }
    // Settings from before the first-launch setup: a drive and a ticked folder mean it was already started.
    if ([json[@"ready"] isKindOfClass:NSNumber.class]) s.ready = [json[@"ready"] boolValue];
    else s.ready = s.destinationRoot.length && [s.folders indexOfObjectPassingTest:^BOOL(DSFolder *f, NSUInteger i, BOOL *stop) { return f.enabled; }] != NSNotFound;
    return s;
}

- (NSDictionary *)jsonPortable:(BOOL)portable {
    NSMutableArray *folders = [NSMutableArray array];
    for (DSFolder *f in self.folders) {
        NSMutableDictionary *d = [@{ @"path": portable ? Portable(f.path) : f.path, @"enabled": @(f.enabled), @"custom": @(f.custom),
                                     @"destination": f.destination, @"mirror": @(f.mirror),
                                     @"mirrorFrom": f.mirrorFromDrive ? @"drive" : @"mac" } mutableCopy];
        if (!portable) {
            [d addEntriesFromDictionary:@{ @"lastCopied": @(f.lastCopied), @"lastErrors": @(f.lastErrors),
                                           @"driveNewerCount": @(f.driveNewerCount), @"driveNewerBytes": @(f.driveNewerBytes),
                                           @"driveNewerItems": f.driveNewerItems, @"lastErrorList": f.lastErrorList }];
            if (f.lastSync) d[@"lastSync"] = @(f.lastSync.timeIntervalSince1970);
        }
        [folders addObject:d];
    }
    return @{ @"destinationRoot": self.destinationRoot, @"autoSync": @(self.autoSync), @"theme": self.theme, @"ready": @(self.ready),
              @"excluded": self.excluded, @"folders": folders,
              @"sourceRoot": portable && self.sourceRoot.length ? Portable(self.sourceRoot) : self.sourceRoot,
              @"knownDrives": self.knownDrives };
}

static BOOL WriteJSON(NSDictionary *json, NSString *path, NSError **error) {
    NSData *data = [NSJSONSerialization dataWithJSONObject:json options:NSJSONWritingPrettyPrinted | NSJSONWritingSortedKeys | NSJSONWritingWithoutEscapingSlashes error:error];
    if (!data) return NO;
    [NSFileManager.defaultManager createDirectoryAtPath:path.stringByDeletingLastPathComponent withIntermediateDirectories:YES attributes:nil error:nil];
    return [data writeToFile:path options:NSDataWritingAtomic error:error];
}

- (void)save { WriteJSON([self jsonPortable:NO], [DSSettings filePath], nil); }

- (BOOL)exportTo:(NSString *)path error:(NSError **)error {
    NSMutableDictionary *json = [[self jsonPortable:YES] mutableCopy];
    json[@"app"] = @"DriveSync";
    return WriteJSON(json, path, error);
}

+ (instancetype)importFrom:(NSString *)path error:(NSError **)error {
    NSData *data = [NSData dataWithContentsOfFile:path options:0 error:error];
    NSDictionary *json = data ? [NSJSONSerialization JSONObjectWithData:data options:0 error:error] : nil;
    if (![json isKindOfClass:NSDictionary.class] || ![json[@"folders"] isKindOfClass:NSArray.class]) {
        if (error && !*error)
            *error = [NSError errorWithDomain:@"DriveSync" code:1 userInfo:@{ NSLocalizedDescriptionKey: L(@"Это не файл настроек DriveSync") }];
        return nil;
    }
    return [self fromJSON:json];
}

- (NSString *)effectiveSourceRoot { return self.sourceRoot.length ? self.sourceRoot : NSHomeDirectory(); }

- (void)changeSourceRoot:(NSString *)root {
    NSString *old = [self effectiveSourceRoot].stringByResolvingSymlinksInPath;
    self.sourceRoot = [root isEqualToString:NSHomeDirectory()] ? @"" : root;
    NSMutableArray *keep = [NSMutableArray array];
    for (DSFolder *f in self.folders) {
        BOOL offered = !f.custom && [f.path.stringByDeletingLastPathComponent.stringByResolvingSymlinksInPath isEqualToString:old];
        if (offered && !f.enabled) continue;   // an unticked suggestion of the old folder
        if (offered) f.custom = YES;            // a ticked one stays, now as added by hand
        [keep addObject:f];
    }
    self.folders = keep;
}

- (void)rememberDrive:(NSString *)root {
    if (!root.length) return;
    NSMutableArray *list = [self.knownDrives mutableCopy];
    [list removeObject:root];
    [list insertObject:root atIndex:0];
    while (list.count > 8) [list removeLastObject];
    self.knownDrives = list;
}

- (void)mergeHomeFolders:(NSString *)home {
    // The system's own folders are never offered (a folder inside them can still be added by hand).
    NSSet *never = [NSSet setWithArray:@[ @"Library", @"Applications", @"Public" ]];
    NSArray *keys = @[ NSURLIsDirectoryKey, NSURLIsSymbolicLinkKey, NSURLIsHiddenKey, NSURLIsPackageKey ];
    NSArray<NSURL *> *items = [NSFileManager.defaultManager contentsOfDirectoryAtURL:[NSURL fileURLWithPath:home]
                                                         includingPropertiesForKeys:keys
                                                                            options:NSDirectoryEnumerationSkipsHiddenFiles
                                                                              error:nil];
    // Gone from the source folder and not ticked: it leaves the list (a ticked one stays and shows it is missing).
    NSString *rootResolved = home.stringByResolvingSymlinksInPath;
    [self.folders filterUsingPredicate:[NSPredicate predicateWithBlock:^BOOL(DSFolder *f, id b) {
        if (f.custom || f.enabled) return YES;
        if (![f.path.stringByDeletingLastPathComponent.stringByResolvingSymlinksInPath isEqualToString:rootResolved]) return YES;
        return [NSFileManager.defaultManager fileExistsAtPath:f.path];
    }]];
    NSMutableSet *known = [NSMutableSet set];
    for (DSFolder *f in self.folders) [known addObject:f.path];
    for (NSURL *url in items) {
        NSDictionary *v = [url resourceValuesForKeys:keys error:nil];
        if (![v[NSURLIsDirectoryKey] boolValue] || [v[NSURLIsSymbolicLinkKey] boolValue] || [v[NSURLIsPackageKey] boolValue]) continue;
        if ([never containsObject:url.lastPathComponent]) continue;
        if ([known containsObject:url.path]) continue;
        DSFolder *f = [DSFolder new];
        f.path = url.path;
        [self.folders addObject:f];
    }
    [self.folders sortUsingComparator:^NSComparisonResult(DSFolder *a, DSFolder *b) {
        NSInteger ra = FolderRank(a), rb = FolderRank(b);
        if (ra != rb) return ra < rb ? NSOrderedAscending : NSOrderedDescending;
        return [a.name localizedStandardCompare:b.name];
    }];
}

- (NSString *)destinationFor:(DSFolder *)folder {
    return [self.destinationRoot stringByAppendingPathComponent:folder.destination.length ? folder.destination : folder.name];
}

- (DSFolder *)folderContaining:(NSString *)path {
    for (DSFolder *f in self.folders)
        if ([path isEqualToString:f.path] || [path hasPrefix:[f.path stringByAppendingString:@"/"]]) return f;
    return nil;
}

- (BOOL)destinationAvailable {
    BOOL dir = NO;
    return self.destinationRoot.length && [NSFileManager.defaultManager fileExistsAtPath:self.destinationRoot isDirectory:&dir] && dir;
}

@end

// ═════════════════════════════ engine ═════════════════════════════

@implementation DSStats
- (instancetype)init {
    if ((self = [super init])) {
        _errors = [NSMutableArray array];
        _copiedPaths = [NSMutableArray array];
        _plannedPaths = [NSMutableArray array];
        _plannedItems = [NSMutableArray array];
        _trashedPaths = [NSMutableArray array];
        _extraPaths = [NSMutableArray array];
    }
    return self;
}
@end

#ifndef SF_DATALESS
#define SF_DATALESS 0x40000000
#endif

static const size_t kChunk = 4 << 20;

@interface DSPlanItem : NSObject
@property (nonatomic, copy) NSString *src, *dst;
@property (nonatomic) long long size;
@end
@implementation DSPlanItem
@end

@implementation DSEngine {
    NSMutableArray<NSString *> *_trashed, *_timeErrors;
    /// Source folders the plan could not read, relative ("" is the root): nothing under them is known to be missing.
    NSMutableArray<NSString *> *_unread;
    /// The source root as the pass found it, and whether it had anything in it.
    struct stat _rootStat;
    BOOL _rootEmpty;
}

- (instancetype)init {
    if ((self = [super init])) {
        _excluded = @[];
        _reserveBytes = 512LL << 20;
        _sourceWinsTies = YES;
    }
    return self;
}

- (BOOL)isExcludedName:(NSString *)name {
    static NSSet *builtIn;
    static dispatch_once_t once;
    dispatch_once(&once, ^{
        builtIn = [NSSet setWithArray:@[ @".DS_Store", @".localized", @".Trash", @".Trashes", @".Spotlight-V100", @".fseventsd",
                                          @".TemporaryItems", @".DocumentRevisions-V100", @"Icon\r", @".com.apple.timemachine.donotpresent",
                                          @".DriveSync-Trash" ]];
    });
    if ([builtIn containsObject:name] || [name hasPrefix:@"._"] || [name hasPrefix:@".dsync-tmp-"] || [name hasPrefix:@".Trash-"]) return YES;
    for (NSString *pattern in self.excluded) {
        if ([pattern hasPrefix:@"*"]) {
            if ([name hasSuffix:[pattern substringFromIndex:1]]) return YES;
        } else if ([name isEqualToString:pattern]) {
            return YES;
        }
    }
    return NO;
}

- (BOOL)cancelled { return self.isCancelled && self.isCancelled(); }

static NSString *Errno(NSString *path, int code) {
    return [NSString stringWithFormat:@"%@ — %s", DSAbbreviate(path), strerror(code)];
}

/// Free bytes on the volume holding `path` (or its nearest existing parent).
static long long FreeBytes(NSString *path) {
    NSString *p = path;
    struct statfs fs;
    while (p.length > 1) {
        if (statfs(p.fileSystemRepresentation, &fs) == 0) return (long long)fs.f_bavail * (long long)fs.f_bsize;
        p = p.stringByDeletingLastPathComponent;
    }
    return LLONG_MAX;
}

/// exFAT and FAT keep no time before 1 January 1980 (local time): an older one comes back as that day. Times
/// before 2 January 1980 UTC compare as equal to each other.
static long long Comparable(long long t) { return t < 315619200 ? 315619200 : t; }

/// Same bytes in both files (read without filling the page cache).
static BOOL SameContent(NSString *a, NSString *b) {
    int fa = open(a.fileSystemRepresentation, O_RDONLY), fb = open(b.fileSystemRepresentation, O_RDONLY);
    BOOL same = fa >= 0 && fb >= 0;
    if (same) {
        fcntl(fa, F_NOCACHE, 1);
        fcntl(fb, F_NOCACHE, 1);
        char *x = malloc(kChunk), *y = malloc(kChunk);
        while (same) {
            ssize_t n = read(fa, x, kChunk), m = read(fb, y, kChunk);
            if (n < 0 || m < 0 || n != m) same = NO;
            else if (n == 0) break;
            else if (memcmp(x, y, (size_t)n) != 0) same = NO;
        }
        free(x);
        free(y);
    }
    if (fa >= 0) close(fa);
    if (fb >= 0) close(fb);
    return same;
}

/// Gives `path` the modification time `mtime` (and access time `atime`).
static int SetTimes(NSString *path, struct timespec atime, struct timespec mtime) {
    struct timeval tv[2] = {
        { .tv_sec = atime.tv_sec, .tv_usec = (int)(atime.tv_nsec / 1000) },
        { .tv_sec = mtime.tv_sec, .tv_usec = (int)(mtime.tv_nsec / 1000) },
    };
    return utimes(path.fileSystemRepresentation, tv) == 0 ? 0 : errno;
}

- (DSStats *)syncSource:(NSString *)source dest:(NSString *)dest relative:(NSString *)relative recursive:(BOOL)recursive {
    DSStats *stats = [DSStats new];
    // A pass that starts inside an excluded folder (node_modules/pkg) has nothing to do, however it was asked for.
    for (NSString *part in relative.pathComponents)
        if ([self isExcludedName:part]) return stats;
    NSString *srcRoot = relative.length ? [source stringByAppendingPathComponent:relative] : source;
    NSString *dstRoot = relative.length ? [dest stringByAppendingPathComponent:relative] : dest;
    struct stat rootStat;
    if (lstat(srcRoot.fileSystemRepresentation, &rootStat) != 0) {
        // A folder that went away between the event and now is not an error.
        if (errno != ENOENT || !relative.length) [stats.errors addObject:Errno(srcRoot, errno)];
        return stats;
    }
    if (!S_ISDIR(rootStat.st_mode)) return stats;
    // One inside the other would copy into itself without end.
    NSString *a = [source.stringByStandardizingPath stringByAppendingString:@"/"], *b = [dest.stringByStandardizingPath stringByAppendingString:@"/"];
    if ([a hasPrefix:b] || [b hasPrefix:a]) {
        [stats.errors addObject:[NSString stringWithFormat:L(@"%@ и %@ — одна папка внутри другой, копирование пропущено"), DSAbbreviate(source), DSAbbreviate(dest)]];
        return stats;
    }

    // ── plan ──
    NSMutableArray<DSPlanItem *> *plan = [NSMutableArray array];
    long long planBytes = 0;
    char *paths[] = { (char *)srcRoot.fileSystemRepresentation, NULL };
    FTS *fts = fts_open(paths, FTS_PHYSICAL | FTS_NOCHDIR, NULL);
    if (!fts) {
        [stats.errors addObject:Errno(srcRoot, errno)];
        return stats;
    }
    size_t rootLen = strlen(paths[0]);
    _rootStat = rootStat;
    _rootEmpty = YES;
    _unread = [NSMutableArray array];
    FTSENT *e;
    while ((e = fts_read(fts))) {
        if ((stats.scanned & 1023) == 0 && [self cancelled]) { stats.cancelled = YES; break; }
        if (e->fts_level == 1) _rootEmpty = NO;
        NSString *name = [NSString stringWithUTF8String:e->fts_name] ?: @"";
        NSString *rel = e->fts_pathlen > rootLen ? [NSString stringWithUTF8String:e->fts_path + rootLen + 1] : @"";
        NSString *target = rel.length ? [dstRoot stringByAppendingPathComponent:rel] : dstRoot;
        switch (e->fts_info) {
            case FTS_D: {
                if (e->fts_level == 0) break;
                if ([self isExcludedName:name]) { fts_set(fts, e, FTS_SKIP); break; }
                if (!recursive && e->fts_level == 1) {
                    struct stat ds;
                    // The drive has this folder: an event of its own covers its changes. New folders are copied whole.
                    if (lstat(target.fileSystemRepresentation, &ds) == 0) fts_set(fts, e, FTS_SKIP);
                }
                break;
            }
            case FTS_F: {
                if ([self isExcludedName:name]) break;
                stats.scanned++;
                struct stat *ss = e->fts_statp;
                if (ss->st_flags & SF_DATALESS) { stats.skippedCloud++; break; }
                struct stat ds;
                BOOL targetExists = lstat(target.fileSystemRepresentation, &ds) == 0;
                BOOL targetIsNewer = NO;
                if (targetExists) {
                    if (!S_ISREG(ds.st_mode)) {
                        [stats.errors addObject:[NSString stringWithFormat:@"%@ — %@", DSAbbreviate(target), L(@"на месте файла папка или ссылка")]];
                        break;
                    }
                    long long delta = Comparable(ss->st_mtimespec.tv_sec) - Comparable(ds.st_mtimespec.tv_sec);
                    if (delta <= 2 && delta >= -2 && (ds.st_size == ss->st_size || !self.sourceWinsTies)) { stats.unchanged++; break; }
                    if (ds.st_size == ss->st_size &&
                        SameContent([NSString stringWithUTF8String:e->fts_path], target)) {
                        // Same bytes, only the times differ (a copy that lost its time): not newer either way. The
                        // drive's copy takes the Mac's time, so the next check finds them equal.
                        stats.unchanged++;
                        if (!self.dryRun && self.fixTargetTimes && !SetTimes(target, ss->st_atimespec, ss->st_mtimespec)) stats.timesFixed++;
                        if (!self.dryRun && self.fixSourceTimes && !SetTimes([NSString stringWithUTF8String:e->fts_path], ds.st_atimespec, ds.st_mtimespec))
                            stats.timesFixed++;
                        break;
                    }
                    // A mirror's source wins: the target's newer version is replaced (and kept in the Trash).
                    targetIsNewer = delta < -2;
                    if (targetIsNewer && !self.mirror) { stats.targetNewer++; break; }
                }
                DSPlanItem *item = [DSPlanItem new];
                item.src = [NSString stringWithUTF8String:e->fts_path];
                item.dst = target;
                item.size = ss->st_size;
                planBytes += item.size;
                [plan addObject:item];
                if (targetExists) stats.replacedCount++;
                if (stats.plannedPaths.count < 200) {
                    [stats.plannedPaths addObject:rel];
                    [stats.plannedItems addObject:@{ @"path": rel, @"size": @(item.size), @"newer": @(targetExists), @"targetNewer": @(targetIsNewer),
                                                     @"targetSize": @(targetExists ? ds.st_size : 0) }];
                }
                break;
            }
            case FTS_DNR:
            case FTS_ERR:
            case FTS_NS:
                [stats.errors addObject:Errno([NSString stringWithUTF8String:e->fts_path], e->fts_errno)];
                // What is under a folder that cannot be read is unknown, not missing: the mirror leaves its copy alone.
                if (e->fts_errno != ENOENT) [_unread addObject:e->fts_info == FTS_NS ? rel.stringByDeletingLastPathComponent : rel];
                break;
            default:  // links (the drive is exFAT: it keeps none), sockets, cycles
                break;
        }
    }
    fts_close(fts);
    stats.plannedCount = (long long)plan.count;
    stats.plannedBytes = planBytes;
    NSMutableArray<NSString *> *extras = [NSMutableArray array];
    if (self.mirror && !stats.cancelled) [self collectExtrasFrom:srcRoot target:dstRoot recursive:recursive into:extras stats:stats];
    if (stats.cancelled || self.dryRun) return stats;
    if (!plan.count) {
        [self trashExtras:extras source:srcRoot root:dstRoot whole:!relative.length stats:stats];
        return stats;
    }

    long long freeBytes = FreeBytes(dstRoot);
    if (planBytes + self.reserveBytes > freeBytes) {
        [stats.errors addObject:[NSString stringWithFormat:L(@"Мало места: нужно %@, свободно %@ (%@)"), DSFormatBytes(planBytes), DSFormatBytes(freeBytes), DSAbbreviate(dstRoot)]];
        return stats;
    }

    // ── copy ──
    long long done = 0;
    _trashed = stats.trashedPaths;
    _timeErrors = stats.errors;
    NSFileManager *fm = NSFileManager.defaultManager;
    for (DSPlanItem *item in plan) {
        if ([self cancelled]) { stats.cancelled = YES; break; }
        if (self.progress) self.progress(item.src, done, planBytes);
        NSString *parent = item.dst.stringByDeletingLastPathComponent;
        NSError *error;
        if (![fm createDirectoryAtPath:parent withIntermediateDirectories:YES attributes:nil error:&error]) {
            [stats.errors addObject:[NSString stringWithFormat:@"%@ — %@", DSAbbreviate(parent), error.localizedDescription]];
            continue;
        }
        long long written = 0;
        int code = [self copyFile:item.src to:item.dst done:done total:planBytes written:&written];
        done += item.size;
        if (code == ECANCELED) { stats.cancelled = YES; break; }
        if (code) {
            [stats.errors addObject:Errno(item.src, code)];
            if (code == ENOSPC) break;
            continue;
        }
        stats.copied++;
        stats.bytesCopied += written;
        [stats.copiedPaths addObject:item.src];
    }
    if (self.progress) self.progress(@"", done, planBytes);
    if (!stats.cancelled) [self trashExtras:extras source:srcRoot root:dstRoot whole:!relative.length stats:stats];
    return stats;
}

/// Mirror: what the target has under `target` that the source lacks. A folder the source lacks is one entry (its
/// files are counted, not listed). One level only when not recursive, as the watcher asks.
- (void)collectExtrasFrom:(NSString *)source target:(NSString *)target recursive:(BOOL)recursive
                     into:(NSMutableArray<NSString *> *)extras stats:(DSStats *)stats {
    struct stat ts;
    if (lstat(target.fileSystemRepresentation, &ts) != 0 || !S_ISDIR(ts.st_mode)) return;
    char *paths[] = { (char *)target.fileSystemRepresentation, NULL };
    FTS *fts = fts_open(paths, FTS_PHYSICAL | FTS_NOCHDIR, NULL);
    if (!fts) return;
    size_t rootLen = strlen(paths[0]);
    NSString *inExtra = nil;  // the missing folder being counted, relative
    FTSENT *e;
    while ((e = fts_read(fts))) {
        if (e->fts_level == 0 || e->fts_info == FTS_DP) continue;
        NSString *name = [NSString stringWithUTF8String:e->fts_name] ?: @"";
        NSString *rel = [NSString stringWithUTF8String:e->fts_path + rootLen + 1] ?: @"";
        if (inExtra && ![rel hasPrefix:[inExtra stringByAppendingString:@"/"]]) inExtra = nil;
        if (inExtra) {
            if (e->fts_info == FTS_F && ![self isExcludedName:name]) { stats.extraCount++; stats.extraBytes += e->fts_statp->st_size; }
            continue;
        }
        if ([self isExcludedName:name]) {
            if (e->fts_info == FTS_D) fts_set(fts, e, FTS_SKIP);
            continue;
        }
        if ([self unread:rel]) {   // under a source folder that could not be read: the plan has reported it
            if (e->fts_info == FTS_D) fts_set(fts, e, FTS_SKIP);
            continue;
        }
        int code = Missing([source stringByAppendingPathComponent:rel]);
        if (code == 0) {
            if (e->fts_info == FTS_D && !recursive && e->fts_level == 1) fts_set(fts, e, FTS_SKIP);
            continue;
        }
        if (code > 0) {
            // Not "no such file": the source could not be asked (gone, input/output error, no permission). Whether
            // the source has it is unknown, so the copy stays.
            if (stats.errors.count < 200)
                [stats.errors addObject:[NSString stringWithFormat:L(@"%@ — %@: копия оставлена как есть"),
                                         DSAbbreviate([source stringByAppendingPathComponent:rel]), @(strerror(code))]];
            if (e->fts_info == FTS_D) fts_set(fts, e, FTS_SKIP);
            continue;
        }
        [extras addObject:rel];
        if (stats.extraPaths.count < 200) [stats.extraPaths addObject:e->fts_info == FTS_D ? [rel stringByAppendingString:@"/"] : rel];
        if (e->fts_info == FTS_D) inExtra = rel;
        else if (e->fts_info == FTS_F || e->fts_info == FTS_SL || e->fts_info == FTS_SLNONE) {
            stats.extraCount++;
            stats.extraBytes += e->fts_statp->st_size;
        }
    }
    fts_close(fts);
}

/// 0: the source has `path`; -1: it does not (no such file, or a file where a folder would be); else the errno of a
/// question that got no answer, which is never taken for "missing".
static int Missing(NSString *path) {
    struct stat st;
    if (lstat(path.fileSystemRepresentation, &st) == 0) return 0;
    return errno == ENOENT || errno == ENOTDIR ? -1 : (errno ?: EIO);
}

- (BOOL)unread:(NSString *)rel {
    for (NSString *folder in _unread)
        if (!folder.length || [rel hasPrefix:[folder stringByAppendingString:@"/"]]) return YES;
    return NO;
}

/// The source folder is still the one the pass read: there, a folder, the same one (a volume that went away leaves
/// nothing or another folder at its path), and it can be listed.
- (BOOL)sourceStillThere:(NSString *)source {
    struct stat now;
    if (lstat(source.fileSystemRepresentation, &now) != 0 || !S_ISDIR(now.st_mode)) return NO;
    if (now.st_dev != _rootStat.st_dev || now.st_ino != _rootStat.st_ino) return NO;
    DIR *dir = opendir(source.fileSystemRepresentation);
    if (!dir) return NO;
    closedir(dir);
    return YES;
}

- (void)trashExtras:(NSArray<NSString *> *)extras source:(NSString *)source root:(NSString *)root whole:(BOOL)whole stats:(DSStats *)stats {
    if (!extras.count) return;
    if (![self sourceStillThere:source]) {
        [stats.errors addObject:[NSString stringWithFormat:L(@"%@ — папка недоступна: зеркало ничего не убрало в корзину"), DSAbbreviate(source)]];
        return;
    }
    // Most of the copy going at once, or all of it because the source is empty, is what a lost source looks like.
    long long had = stats.unchanged + stats.replacedCount + stats.extraCount;
    if (!self.allowMassTrash && ((stats.extraCount >= 50 && stats.extraCount * 2 > had) || (whole && _rootEmpty))) {
        stats.extrasHeld = YES;
        return;
    }
    for (NSString *rel in extras) {
        if ([self cancelled]) { stats.cancelled = YES; return; }
        NSString *path = [root stringByAppendingPathComponent:rel];
        // Asked once more, now: only what the source still answers "no such file" for goes.
        int code = Missing([source stringByAppendingPathComponent:rel]);
        if (code > 0) [stats.errors addObject:[NSString stringWithFormat:L(@"%@ — %@: копия оставлена как есть"),
                                               DSAbbreviate([source stringByAppendingPathComponent:rel]), @(strerror(code))]];
        if (code >= 0) continue;
        if (![self sourceStillThere:source]) {
            [stats.errors addObject:[NSString stringWithFormat:L(@"%@ — папка недоступна: зеркало ничего не убрало в корзину"), DSAbbreviate(source)]];
            return;
        }
        NSURL *trashed = nil;
        NSError *error;
        if ([NSFileManager.defaultManager trashItemAtURL:[NSURL fileURLWithPath:path] resultingItemURL:&trashed error:&error])
            [stats.trashedPaths addObject:trashed.path ?: path];
        else
            [stats.errors addObject:[NSString stringWithFormat:@"%@ — %@", DSAbbreviate(path), error.localizedDescription]];
    }
}

/// Copies into a temporary file next to the target, gives it the source's times and renames it over the target, so
/// an interrupted copy never leaves a half file under the real name. 0 or an errno; ECANCELED when stopped.
- (int)copyFile:(NSString *)src to:(NSString *)dst done:(long long)done total:(long long)total written:(long long *)written {
    int in = open(src.fileSystemRepresentation, O_RDONLY);
    if (in < 0) return errno;
    struct stat ss;
    if (fstat(in, &ss) != 0) { int c = errno; close(in); return c; }
    fcntl(in, F_NOCACHE, 1);
    NSString *tmp = [dst.stringByDeletingLastPathComponent stringByAppendingPathComponent:
                     [NSString stringWithFormat:@".dsync-tmp-%@", [NSUUID.UUID.UUIDString substringToIndex:8]]];
    int out = open(tmp.fileSystemRepresentation, O_WRONLY | O_CREAT | O_TRUNC, 0644);
    if (out < 0) { int c = errno; close(in); return c; }
    fcntl(out, F_NOCACHE, 1);
    char *buf = malloc(kChunk);
    int result = 0;
    long long copied = 0;
    while (1) {
        if ([self cancelled]) { result = ECANCELED; break; }
        ssize_t n = read(in, buf, kChunk);
        if (n < 0) { if (errno == EINTR) continue; result = errno; break; }
        if (n == 0) break;
        ssize_t off = 0;
        while (off < n) {
            ssize_t w = write(out, buf + off, (size_t)(n - off));
            if (w < 0) { if (errno == EINTR) continue; result = errno; break; }
            off += w;
        }
        if (result) break;
        copied += n;
        if (self.progress && copied >= (long long)kChunk) self.progress(src, done + copied, total);
    }
    free(buf);
    close(in);
    // All the data on the drive before the times are set: a write the driver flushes later moves the time to now
    // (seen on exFAT), and the copy would look newer than the Mac's file.
    if (!result && fsync(out) != 0) result = errno;
    if (close(out) != 0 && !result) result = errno;
    if (!result) {
        SetTimes(tmp, ss.st_atimespec, ss.st_mtimespec);
        struct stat old;
        if (self.trashReplaced && lstat(dst.fileSystemRepresentation, &old) == 0) {
            NSURL *trashed = nil;
            if ([NSFileManager.defaultManager trashItemAtURL:[NSURL fileURLWithPath:dst] resultingItemURL:&trashed error:nil])
                [_trashed addObject:trashed.path ?: @""];
            else
                result = EPERM;
        }
        if (!result && rename(tmp.fileSystemRepresentation, dst.fileSystemRepresentation) != 0) result = errno;
        // Check the time it ended up with, and set it once more if it moved.
        struct stat done;
        if (!result && lstat(dst.fileSystemRepresentation, &done) == 0 &&
            llabs(Comparable(done.st_mtimespec.tv_sec) - Comparable(ss.st_mtimespec.tv_sec)) > 2) {
            int code = SetTimes(dst, ss.st_atimespec, ss.st_mtimespec);
            if (!code && lstat(dst.fileSystemRepresentation, &done) == 0 &&
                llabs(Comparable(done.st_mtimespec.tv_sec) - Comparable(ss.st_mtimespec.tv_sec)) > 2)
                code = EIO;
            if (code) [_timeErrors addObject:[NSString stringWithFormat:L(@"%@ — дата изменения не сохранилась"), DSAbbreviate(dst)]];
        }
    }
    if (result) unlink(tmp.fileSystemRepresentation);
    else *written = copied;
    return result;
}

@end

// ═════════════════════════════ watcher ═════════════════════════════

@implementation DSWatcher {
    FSEventStreamRef _stream;
    void (^_onChange)(NSString *, BOOL);
}

static void Callback(ConstFSEventStreamRef stream, void *info, size_t count, void *paths, const FSEventStreamEventFlags flags[],
                     const FSEventStreamEventId ids[]) {
    DSWatcher *watcher = (__bridge DSWatcher *)info;
    NSArray *list = (__bridge NSArray *)paths;
    for (size_t i = 0; i < count; i++) {
        BOOL whole = (flags[i] & (kFSEventStreamEventFlagMustScanSubDirs | kFSEventStreamEventFlagRootChanged)) != 0;
        NSString *path = list[i];
        if ([path hasSuffix:@"/"] && path.length > 1) path = [path substringToIndex:path.length - 1];
        if (watcher->_onChange) watcher->_onChange(path, whole);
    }
}

- (instancetype)initWithPaths:(NSArray<NSString *> *)paths onChange:(void (^)(NSString *, BOOL))onChange {
    if ((self = [super init])) {
        _onChange = [onChange copy];
        if (!paths.count) return self;
        FSEventStreamContext context = { 0, (__bridge void *)self, NULL, NULL, NULL };
        _stream = FSEventStreamCreate(NULL, Callback, &context, (__bridge CFArrayRef)paths, kFSEventStreamEventIdSinceNow, 0.5,
                                      kFSEventStreamCreateFlagUseCFTypes | kFSEventStreamCreateFlagWatchRoot);
        if (_stream) {
            FSEventStreamSetDispatchQueue(_stream, dispatch_get_main_queue());
            FSEventStreamStart(_stream);
        }
    }
    return self;
}

- (void)stop {
    if (!_stream) return;
    FSEventStreamStop(_stream);
    FSEventStreamInvalidate(_stream);
    FSEventStreamRelease(_stream);
    _stream = NULL;
    _onChange = nil;
}

- (void)dealloc { [self stop]; }

@end
