#import "DSModel.h"
#import <ServiceManagement/ServiceManagement.h>
#include <fcntl.h>
#include <unistd.h>

NSNotificationName const DSModelDidChangeNotification = @"DSModelDidChange";
NSNotificationName const DSProgressDidChangeNotification = @"DSProgressDidChange";

/// Seconds of quiet after a change before it is copied: short, so the drive keeps up; a file still being written is
/// copied again once it changes (its time moves on).
static const NSTimeInterval kSettleDelay = 1.5;
/// A full pass while the drive stays connected, for anything the events missed.
static const NSTimeInterval kFullPassInterval = 3600;

@implementation DSLogLine
@end

/// One piece of work: a folder, whole or one level of a subfolder.
@interface DSJob : NSObject
@property (nonatomic, copy) NSString *folderPath, *relative;
@property (nonatomic) BOOL recursive;
/// Drive → Mac: take what the drive has newer.
@property (nonatomic) BOOL pull;
/// Asked for by the user: an "all on the drive already" result is worth a log line.
@property (nonatomic) BOOL manual;
/// Once, on request: the target becomes an exact copy of the source (pull: the Mac of the drive).
@property (nonatomic) BOOL exact;
/// The user has seen how much the mirror removes and said yes: an unusually large removal is not held back.
@property (nonatomic) BOOL allowMass;
@property (nonatomic, readonly) NSString *key;
@end
@implementation DSJob
- (NSString *)key { return [self.folderPath stringByAppendingFormat:@"|%@|%d|%d", self.relative, self.pull, self.exact]; }
@end

@implementation DSModel {
    NSMutableSet<NSString *> *_askedMass;
    BOOL _pulling;
    DSSettings *_settings;
    NSMutableArray<DSJob *> *_queue;
    NSMutableArray<DSLogLine *> *_log;
    NSMutableDictionary<NSString *, DSJob *> *_pending;
    NSTimer *_settleTimer, *_fullPassTimer;
    DSWatcher *_watcher;
    NSTimer *_listTimer;
    dispatch_queue_t _worker;
    volatile BOOL _cancel;
    BOOL _progressPosted;
    BOOL _driveWasThere;
}

+ (DSModel *)shared {
    static DSModel *model;
    static dispatch_once_t once;
    dispatch_once(&once, ^{ model = [DSModel new]; });
    return model;
}

- (instancetype)init {
    if ((self = [super init])) {
        _settings = [DSSettings load];
        [_settings mergeHomeFolders:[self sourceFolder]];
        _queue = [NSMutableArray array];
        _log = [NSMutableArray array];
        _pending = [NSMutableDictionary dictionary];
        _currentFile = @"";
        _worker = dispatch_queue_create("drivesync.copy", DISPATCH_QUEUE_SERIAL);
    }
    return self;
}

/// The folder whose subfolders are offered: the one chosen in Settings, else the home folder. DRIVESYNC_HOME stands
/// in for the home folder (README screenshots).
- (NSString *)sourceFolder {
    NSString *env = NSProcessInfo.processInfo.environment[@"DRIVESYNC_HOME"];
    if (_settings.sourceRoot.length) return _settings.sourceRoot;
    return env.length ? env : NSHomeDirectory();
}

- (DSSettings *)settings { return _settings; }
- (NSArray<DSLogLine *> *)log { return _log; }

- (NSSet<NSString *> *)queuedPaths {
    NSMutableSet *set = [NSMutableSet set];
    for (DSJob *job in _queue) [set addObject:job.folderPath];
    return set;
}

- (void)changed { [NSNotificationCenter.defaultCenter postNotificationName:DSModelDidChangeNotification object:self]; }

- (void)addLog:(NSString *)text level:(NSInteger)level {
    DSLogLine *line = [DSLogLine new];
    line.date = [NSDate date];
    line.text = text;
    line.level = level;
    [_log insertObject:line atIndex:0];
    if (_log.count > 500) [_log removeLastObject];
}

- (void)clearLog {
    [_log removeAllObjects];
    [self changed];
}

// ───────────── lifecycle ─────────────

/// The list follows the source folder as it is now: new subfolders appear, unticked ones that are gone leave.
- (void)refreshSourceFolders {
    NSArray *before = [_settings.folders valueForKey:@"path"];
    [_settings mergeHomeFolders:[self sourceFolder]];
    if ([before isEqualToArray:[_settings.folders valueForKey:@"path"]]) return;
    [self saveSettings];
    [self rebuildWatcher];
    [self changed];
}

- (void)start {
    [self saveSettings];
    [NSNotificationCenter.defaultCenter addObserverForName:NSApplicationDidBecomeActiveNotification object:nil queue:NSOperationQueue.mainQueue
                                                usingBlock:^(NSNotification *n) { [self refreshSourceFolders]; }];
    _listTimer = [NSTimer scheduledTimerWithTimeInterval:5 repeats:YES block:^(NSTimer *t) {
        if (NSApp.isActive) [self refreshSourceFolders];
    }];
    _listTimer.tolerance = 1;
    NSNotificationCenter *ws = NSWorkspace.sharedWorkspace.notificationCenter;
    __weak DSModel *weak = self;
    for (NSNotificationName name in @[ NSWorkspaceDidMountNotification, NSWorkspaceDidUnmountNotification ])
        [ws addObserverForName:name object:nil queue:NSOperationQueue.mainQueue usingBlock:^(NSNotification *n) { [weak driveChanged]; }];
    _fullPassTimer = [NSTimer scheduledTimerWithTimeInterval:kFullPassInterval repeats:YES block:^(NSTimer *t) {
        DSModel *s = weak;
        if (s && (s->_settings.autoSync && s->_settings.ready) && !s.running && [s->_settings destinationAvailable]) [s queueAll:NO];
    }];
    _fullPassTimer.tolerance = 300;
    [self rebuildWatcher];
    _driveWasThere = [_settings destinationAvailable];
    if (_driveWasThere) {
        [self addLog:[NSString stringWithFormat:L(@"Диск %@ подключён"), _settings.destinationRoot.lastPathComponent] level:0];
        if ((_settings.autoSync && _settings.ready)) [self queueAll:NO];
    } else if (!_settings.destinationRoot.length) {
        [self addLog:L(@"Диск не выбран: выберите папку на внешнем диске") level:0];
    } else {
        [self addLog:[NSString stringWithFormat:L(@"Диск %@ не подключён — жду"), _settings.destinationRoot.lastPathComponent] level:0];
    }
    if (!_settings.ready)
        [self addLog:L(@"Выберите папки, место и режим каждой, затем нажмите «Начать синхронизацию»") level:0];
    [self changed];
}

- (void)driveChanged {
    BOOL there = [_settings destinationAvailable];
    if (there == _driveWasThere) {
        [self changed];
        return;
    }
    _driveWasThere = there;
    [self rebuildWatcher];   // folders mirrored from the drive are watched there
    NSString *name = _settings.destinationRoot.lastPathComponent;
    if (there) {
        [self addLog:[NSString stringWithFormat:L(@"Диск %@ подключён"), name] level:0];
        if ((_settings.autoSync && _settings.ready)) [self queueAll:NO];
    } else {
        [self addLog:[NSString stringWithFormat:L(@"Диск %@ отключён"), name] level:2];
        [self stop];
    }
    [self changed];
}

- (void)saveSettings { [_settings save]; }

// ───────────── watching ─────────────

- (void)rebuildWatcher {
    [_watcher stop];
    NSMutableArray *paths = [NSMutableArray array];
    for (DSFolder *f in _settings.folders) {
        if (!f.enabled) continue;
        // A folder mirrored from the drive is watched on the drive: that is where the work happens.
        if (f.mirror && f.mirrorFromDrive) { if ([_settings destinationAvailable]) [paths addObject:[_settings destinationFor:f]]; }
        else [paths addObject:f.path];
    }
    __weak DSModel *weak = self;
    _watcher = [[DSWatcher alloc] initWithPaths:paths onChange:^(NSString *path, BOOL recursive) { [weak noticed:path recursive:recursive]; }];
}

- (void)noticed:(NSString *)path recursive:(BOOL)recursive {
    if (!(_settings.autoSync && _settings.ready)) return;
    DSFolder *folder = nil;
    NSString *root = nil;
    for (DSFolder *f in _settings.folders) {
        if (!f.enabled) continue;
        NSString *watched = f.mirror && f.mirrorFromDrive ? [_settings destinationFor:f] : f.path;
        if ([path isEqualToString:watched] || [path hasPrefix:[watched stringByAppendingString:@"/"]]) { folder = f; root = watched; break; }
    }
    if (!folder) return;
    NSString *relative = path.length > root.length ? [path substringFromIndex:root.length + 1] : @"";
    DSEngine *probe = [DSEngine new];
    probe.excluded = _settings.excluded;
    for (NSString *part in relative.pathComponents)
        if ([probe isExcludedName:part]) return;
    DSJob *job = [DSJob new];
    job.folderPath = folder.path;
    job.relative = relative;
    job.recursive = recursive;
    DSJob *old = _pending[job.key];
    if (old) old.recursive = old.recursive || recursive;
    else _pending[job.key] = job;
    [_settleTimer invalidate];
    __weak DSModel *weak = self;
    _settleTimer = [NSTimer scheduledTimerWithTimeInterval:kSettleDelay repeats:NO block:^(NSTimer *t) { [weak flushPending]; }];
}

- (void)flushPending {
    if (![_settings destinationAvailable]) {
        [_pending removeAllObjects];
        return;
    }
    for (DSJob *job in _pending.allValues) [self enqueue:job];
    [_pending removeAllObjects];
    [self pump];
}

// ───────────── the queue ─────────────

- (void)enqueue:(DSJob *)job {
    for (DSJob *queued in _queue) {
        // A whole pass of the folder already waiting covers anything inside it.
        if (!job.pull && !queued.pull && [queued.folderPath isEqualToString:job.folderPath] && queued.recursive && !queued.relative.length) {
            queued.allowMass = queued.allowMass || (job.allowMass && !queued.exact);
            return;
        }
        if ([queued.key isEqualToString:job.key]) {
            queued.recursive = queued.recursive || job.recursive;
            return;
        }
    }
    [_queue addObject:job];
}

- (void)syncAll {
    // The first press after setting up is the start: until then nothing is copied by itself.
    if (!_settings.ready) {
        _settings.ready = YES;
        [self saveSettings];
        [self rebuildWatcher];
        [self addLog:L(@"Синхронизация начата") level:1];
    }
    [self queueAll:YES];
}

- (void)queueAll:(BOOL)manual {
    if (manual) [_askedMass removeAllObjects];   // a pass the user asked for may ask them again
    if (![_settings destinationAvailable]) {
        [self addLog:[NSString stringWithFormat:L(@"Диск %@ не подключён"), _settings.destinationRoot] level:2];
        [self changed];
        return;
    }
    NSInteger n = 0;
    for (DSFolder *f in _settings.folders) {
        if (!f.enabled) continue;
        DSJob *job = [DSJob new];
        job.folderPath = f.path;
        job.relative = @"";
        job.recursive = YES;
        job.manual = manual;
        [self enqueue:job];
        n++;
    }
    if (!n) [self addLog:L(@"Ни одна папка не выбрана") level:0];
    [self pump];
    [self changed];
}

- (void)syncFolder:(DSFolder *)folder { [self syncFolder:folder allowMass:NO]; }

- (void)trashHeldExtras:(DSFolder *)folder { [self syncFolder:folder allowMass:YES]; }

- (void)syncFolder:(DSFolder *)folder allowMass:(BOOL)allowMass {
    [_askedMass removeObject:folder.path];   // a pass the user asked for may ask them again
    if (![_settings destinationAvailable]) {
        [self addLog:[NSString stringWithFormat:L(@"Диск %@ не подключён"), _settings.destinationRoot] level:2];
        [self changed];
        return;
    }
    DSJob *job = [DSJob new];
    job.folderPath = folder.path;
    job.relative = @"";
    job.recursive = YES;
    job.manual = YES;
    job.allowMass = allowMass;
    [self enqueue:job];
    [self pump];
    [self changed];
}

- (void)stop {
    BOOL had = _running || _queue.count;
    [_queue removeAllObjects];
    [_pending removeAllObjects];
    _cancel = YES;
    if (had) [self addLog:L(@"Остановлено") level:0];
    [self changed];
}

- (DSFolder *)folderForPath:(NSString *)path {
    for (DSFolder *f in _settings.folders)
        if ([f.path isEqualToString:path]) return f;
    return nil;
}

- (void)pump {
    if (_running || !_queue.count) return;
    DSJob *job = _queue.firstObject;
    [_queue removeObjectAtIndex:0];
    DSFolder *folder = [self folderForPath:job.folderPath];
    if (!folder || (!folder.enabled && !job.pull) || ![_settings destinationAvailable]) {
        [self pump];
        return;
    }
    _running = YES;
    _pulling = job.pull;
    _cancel = NO;
    _currentFolder = folder;
    _currentFile = @"";
    _doneBytes = _totalBytes = 0;
    BOOL whole = job.recursive && !job.relative.length;
    if (job.pull) [self addLog:[NSString stringWithFormat:L(@"%@: забираю с %@ на %@"), folder.name, [self driveVolume], [self sourceVolumeOf:folder]] level:0];
    [self changed];

    __weak DSModel *weak = self;
    DSEngine *(^make)(void) = ^DSEngine * {
        DSEngine *engine = [DSEngine new];
        engine.excluded = self->_settings.excluded;
        engine.isCancelled = ^BOOL { DSModel *s = weak; return !s || s->_cancel; };
        engine.progress = ^(NSString *file, long long done, long long total) { [weak progressFile:file done:done total:total]; };
        return engine;
    };
    DSEngine *push = make(), *pull = make();
    // Room to leave on the drive: 512 MB, or 5 % of a small one.
    long long total = 0;
    [self driveName:nil free:nil total:&total];
    if (total > 0) push.reserveBytes = MIN(push.reserveBytes, total / 20);
    // Drive → Mac: the Mac wins ties, and a Mac file that gets replaced goes to the Trash. Either way a drive copy
    // with the Mac's bytes but another time gets the Mac's time.
    push.fixTargetTimes = YES;
    // A mirror: the drive's copy is made the Mac's; what goes is kept in the Trash.
    push.mirror = folder.mirror || (job.exact && !job.pull);
    push.trashReplaced = push.mirror;
    // An exact copy is asked for from the comparison, which lists what goes; a mirror's own passes ask before a
    // removal that looks like a lost source.
    push.allowMassTrash = pull.allowMassTrash = job.exact || job.allowMass;
    pull.mirror = job.exact && job.pull;
    pull.sourceWinsTies = NO;
    pull.trashReplaced = YES;
    pull.fixSourceTimes = YES;
    // A folder mirrored from the drive: every pass goes drive → Mac, the drive wins, the Mac's extras to the Trash.
    BOOL fromDrive = folder.mirror && folder.mirrorFromDrive && !job.exact && !job.pull;
    if (fromDrive) {
        pull.mirror = YES;
        pull.sourceWinsTies = YES;
        pull.fixSourceTimes = NO;   // the drive is the original: the Mac's copy takes its times
        pull.fixTargetTimes = YES;
    }
    NSString *mac = folder.path, *drive = [_settings destinationFor:folder];
    dispatch_async(_worker, ^{
        DSStats *stats = nil, *check = nil;
        if (fromDrive) {
            stats = [pull syncSource:drive dest:mac relative:job.relative recursive:job.recursive];
        } else if (job.pull) {
            stats = [pull syncSource:drive dest:mac relative:@"" recursive:YES];
        } else {
            stats = [push syncSource:mac dest:drive relative:job.relative recursive:job.recursive];
        }
        // After a whole pass either way: what does the drive still have that the Mac lacks or has older?
        BOOL dir = NO;
        // A mirror has nothing newer on the drive by definition: its pass makes the drive equal.
        if ((whole || job.pull) && !folder.mirror && !stats.cancelled && [NSFileManager.defaultManager fileExistsAtPath:drive isDirectory:&dir] && dir) {
            pull.dryRun = YES;
            pull.mirror = NO;
            pull.progress = nil;
            check = [pull syncSource:drive dest:mac relative:@"" recursive:YES];
        }
        dispatch_async(dispatch_get_main_queue(), ^{ [weak finished:job folder:folder stats:stats check:check whole:whole]; });
    });
}

- (void)progressFile:(NSString *)file done:(long long)done total:(long long)total {
    // Called on the worker: keep the newest numbers, redraw at most five times a second.
    @synchronized(self) {
        _currentFile = file;
        _doneBytes = done;
        _totalBytes = total;
        if (_progressPosted) return;
        _progressPosted = YES;
    }
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (int64_t)(0.2 * NSEC_PER_SEC)), dispatch_get_main_queue(), ^{
        @synchronized(self) { self->_progressPosted = NO; }
        [NSNotificationCenter.defaultCenter postNotificationName:DSProgressDidChangeNotification object:self];
    });
}

- (void)finished:(DSJob *)job folder:(DSFolder *)folder stats:(DSStats *)stats check:(DSStats *)check whole:(BOOL)whole {
    _running = NO;
    _pulling = NO;
    _currentFolder = nil;
    _currentFile = @"";
    _sessionCopied += stats.copied;
    _sessionBytes += stats.bytesCopied;
    NSString *where = job.relative.length ? [folder.name stringByAppendingPathComponent:job.relative] : folder.name;
    if (folder.mirror && folder.mirrorFromDrive && !job.exact && !job.pull) {
        if (stats.copied || stats.trashedPaths.count)
            [self addLog:[NSString stringWithFormat:L(@"%@: %@ → %@ — скопировано %lld (%@), в корзину %lld"), where, [self driveVolume], [self sourceVolumeOf:folder], stats.copied,
                          DSFormatBytes(stats.bytesCopied), (long long)stats.trashedPaths.count] level:1];
        else if (whole && job.manual && !stats.cancelled && !stats.errors.count)
            [self addLog:[NSString stringWithFormat:L(@"%@: на %@ уже всё как на %@"), folder.name, [self sourceVolumeOf:folder], [self driveVolume]] level:1];
    } else if (job.exact) {
        NSString *source = [self sourceVolumeOf:folder], *drive = [self driveVolume];
        [self addLog:[NSString stringWithFormat:L(@"%@: на %@ теперь точная копия с %@ — скопировано %lld, в корзину %lld"),
                      folder.name, job.pull ? source : drive, job.pull ? drive : source, stats.copied, (long long)stats.trashedPaths.count]
               level:stats.errors.count ? 2 : 1];
    } else if (job.pull) {
        [self addLog:[NSString stringWithFormat:L(@"%@: на %@ забрано %lld (%@)"), folder.name, [self sourceVolumeOf:folder], stats.copied, DSFormatBytes(stats.bytesCopied)]
               level:stats.copied ? 1 : 0];
    } else if (stats.copied == 1) {
        [self addLog:[NSString stringWithFormat:@"%@: %@ (%@)", folder.name, DSAbbreviate(stats.copiedPaths.firstObject), DSFormatBytes(stats.bytesCopied)] level:1];
    } else if (stats.copied) {
        [self addLog:[NSString stringWithFormat:L(@"%@: скопировано %lld (%@)"), where, stats.copied, DSFormatBytes(stats.bytesCopied)] level:1];
    } else if (whole && job.manual && !stats.cancelled && !stats.errors.count) {
        [self addLog:[NSString stringWithFormat:L(@"%@: всё уже на диске (%lld файлов)"), folder.name, stats.unchanged] level:1];
    }
    if (folder.mirror && !folder.mirrorFromDrive && !job.pull && !job.exact && stats.trashedPaths.count)
        [self addLog:[NSString stringWithFormat:L(@"%@: зеркало — в корзину на %@ отправлено %lld"), where, [self driveVolume],
                      (long long)stats.trashedPaths.count] level:1];
    if (stats.extrasHeld && ![_askedMass containsObject:folder.path]) {
        BOOL fromDrive = folder.mirror && folder.mirrorFromDrive;
        NSString *side = fromDrive ? [self sourceVolumeOf:folder] : [self driveVolume];
        [self addLog:[NSString stringWithFormat:L(@"%@: зеркало оставило на %@ %lld файлов (%@), которых нет в источнике — так много убирается только после подтверждения"),
                      folder.name, side, stats.extraCount, DSFormatBytes(stats.extraBytes)] level:2];
        if (!_askedMass) _askedMass = [NSMutableSet set];
        [_askedMass addObject:folder.path];   // asked once; again after the next pass the user starts
        if (self.confirmMassTrash) self.confirmMassTrash(folder, stats);
    }
    if (folder.mirror) {
        folder.driveNewerCount = folder.driveNewerBytes = 0;
        folder.driveNewerItems = @[];
    }
    if (whole && stats.skippedCloud)
        [self addLog:[NSString stringWithFormat:L(@"%@: пропущено %lld файлов iCloud, не скачанных на %@"), folder.name, stats.skippedCloud, [self sourceVolumeOf:folder]] level:0];
    NSUInteger shown = 0;
    for (NSString *error in stats.errors) {
        if (shown++ == 20) {
            [self addLog:[NSString stringWithFormat:L(@"%@: и ещё ошибок — %lu"), folder.name, (unsigned long)(stats.errors.count - 20)] level:2];
            break;
        }
        [self addLog:error level:2];
    }
    if (check) {
        BOOL was = folder.driveNewerCount > 0;
        folder.driveNewerCount = check.plannedCount;
        folder.driveNewerBytes = check.plannedBytes;
        folder.driveNewerItems = check.plannedItems;
        if (check.plannedCount && (!was || job.pull))
            [self addLog:[NSString stringWithFormat:L(@"%@: на %@ есть новее, чем на %@ — %lld (%@)"), folder.name, [self driveVolume], [self sourceVolumeOf:folder], check.plannedCount,
                          DSFormatBytes(check.plannedBytes)] level:0];
    }
    if (!stats.cancelled && !job.pull) {
        folder.lastSync = [NSDate date];
        if (whole) {
            folder.lastCopied = stats.copied;
            folder.lastErrors = (long long)stats.errors.count;
            folder.lastErrorList = [stats.errors subarrayWithRange:NSMakeRange(0, MIN(stats.errors.count, (NSUInteger)50))];
        } else {
            folder.lastCopied += stats.copied;
            if (stats.errors.count) {
                NSArray *all = [folder.lastErrorList arrayByAddingObjectsFromArray:stats.errors];
                folder.lastErrorList = [all subarrayWithRange:NSMakeRange(0, MIN(all.count, (NSUInteger)50))];
                folder.lastErrors = (long long)all.count;
            }
        }
    }
    [self saveSettings];
    [self changed];
    [self pump];
}

- (void)pullFolder:(DSFolder *)folder {
    if (![_settings destinationAvailable]) return;
    DSJob *job = [DSJob new];
    job.folderPath = folder.path;
    job.relative = @"";
    job.recursive = YES;
    job.pull = YES;
    [self enqueue:job];
    [self pump];
    [self changed];
}

- (void)makeExact:(DSFolder *)folder fromDrive:(BOOL)fromDrive {
    if (![_settings destinationAvailable]) return;
    DSJob *job = [DSJob new];
    job.folderPath = folder.path;
    job.relative = @"";
    job.recursive = YES;
    job.pull = fromDrive;
    job.exact = YES;
    job.manual = YES;
    [self enqueue:job];
    [self pump];
    [self changed];
}

- (void)compare:(DSFolder *)folder done:(void (^)(DSStats *macToDrive))done {
    // One dry run of "make the drive like the Mac" lists every difference: what only the Mac has and what differs
    // (planned, with which side is newer), what only the drive has (extras).
    DSEngine *engine = [DSEngine new];
    engine.excluded = _settings.excluded;
    engine.mirror = YES;
    engine.dryRun = YES;
    NSString *mac = folder.path, *drive = [_settings destinationFor:folder];
    dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0), ^{
        DSStats *stats = [engine syncSource:mac dest:drive relative:@"" recursive:YES];
        dispatch_async(dispatch_get_main_queue(), ^{ done(stats); });
    });
}

- (long long)driveNewerTotal {
    long long n = 0;
    for (DSFolder *f in _settings.folders)
        if (f.enabled) n += f.driveNewerCount;
    return n;
}

// ───────────── settings ─────────────

- (void)setFolder:(DSFolder *)folder enabled:(BOOL)enabled {
    folder.enabled = enabled;
    [self saveSettings];
    [self rebuildWatcher];
    if (enabled && (_settings.autoSync && _settings.ready) && [_settings destinationAvailable]) [self syncFolder:folder];
    if (!enabled) {
        [_queue filterUsingPredicate:[NSPredicate predicateWithBlock:^BOOL(DSJob *job, id b) { return ![job.folderPath isEqualToString:folder.path]; }]];
        if (_currentFolder == folder) _cancel = YES;
    }
    [self changed];
}

- (void)addFolder:(NSString *)path {
    for (DSFolder *f in _settings.folders) {
        if ([f.path isEqualToString:path]) {
            [self setFolder:f enabled:YES];
            return;
        }
    }
    DSFolder *f = [DSFolder new];
    f.path = path;
    f.custom = YES;
    [_settings.folders addObject:f];
    [_settings mergeHomeFolders:[self sourceFolder]];
    [self setFolder:f enabled:YES];
}

- (void)removeFolder:(DSFolder *)folder {
    if (!folder.custom && [NSFileManager.defaultManager fileExistsAtPath:folder.path]) return;
    if (_currentFolder == folder) _cancel = YES;
    [_settings.folders removeObject:folder];
    [self saveSettings];
    [self rebuildWatcher];
    [self changed];
}

- (void)setDestination:(NSString *)path {
    [self stop];
    _settings.destinationRoot = path;
    [_settings rememberDrive:path];
    [self saveSettings];
    _driveWasThere = !_settings.destinationAvailable;
    [self driveChanged];
}

+ (NSString *)volumeNameAt:(NSString *)path {
    // The name the system shows for the volume holding the path: "Macintosh HD", "9100PRO".
    NSURL *url = [NSURL fileURLWithPath:path];
    while (url.path.length > 1 && ![NSFileManager.defaultManager fileExistsAtPath:url.path]) url = url.URLByDeletingLastPathComponent;
    NSString *name = nil;
    [url getResourceValue:&name forKey:NSURLVolumeLocalizedNameKey error:nil];
    return name.length ? name : path.lastPathComponent;
}

- (NSString *)sourceVolumeOf:(DSFolder *)folder { return [DSModel volumeNameAt:folder.path]; }
- (NSString *)homeVolume { return [DSModel volumeNameAt:[self sourceFolder]]; }
- (NSString *)driveVolume {
    if (!_settings.destinationRoot.length) return L(@"Диск");
    // Both sides on one volume (a folder used as the drive): the drive side is named by its folder.
    NSString *name = [DSModel volumeNameAt:_settings.destinationRoot];
    return [name isEqualToString:[self homeVolume]] ? _settings.destinationRoot.lastPathComponent : name;
}

- (void)setFolder:(DSFolder *)folder destination:(NSString *)relative {
    folder.destination = relative ?: @"";
    folder.driveNewerCount = folder.driveNewerBytes = 0;
    folder.driveNewerItems = @[];
    [self saveSettings];
    if (folder.enabled && (_settings.autoSync && _settings.ready) && [_settings destinationAvailable]) [self syncFolder:folder];
    [self changed];
}

- (NSString *)relativeDestination:(NSString *)path {
    NSString *root = _settings.destinationRoot.stringByStandardizingPath, *p = path.stringByStandardizingPath;
    if (!root.length || ![p hasPrefix:[root stringByAppendingString:@"/"]]) return nil;
    return [p substringFromIndex:root.length + 1];
}

- (void)setFolder:(DSFolder *)folder mirror:(BOOL)mirror {
    [self setFolder:folder mirror:mirror fromDrive:folder.mirrorFromDrive];
}

- (void)setFolder:(DSFolder *)folder mirror:(BOOL)mirror fromDrive:(BOOL)fromDrive {
    folder.mirror = mirror;
    folder.mirrorFromDrive = mirror && fromDrive;
    [self saveSettings];
    [self rebuildWatcher];
    if (mirror) {
        NSString *from = fromDrive ? [self driveVolume] : [self sourceVolumeOf:folder], *to = fromDrive ? [self sourceVolumeOf:folder] : [self driveVolume];
        [self addLog:[NSString stringWithFormat:L(@"%@: зеркало %@ → %@ включено"), folder.name, from, to] level:0];
    }
    // Turned on from the preview that lists what goes: that is the user's yes for the first pass.
    if (folder.enabled && (_settings.autoSync && _settings.ready) && [_settings destinationAvailable]) [self syncFolder:folder allowMass:mirror];
    [self changed];
}

- (void)previewMirror:(DSFolder *)folder done:(void (^)(DSStats *stats))done {
    [self previewMirror:folder fromDrive:NO done:done];
}

- (void)previewMirror:(DSFolder *)folder fromDrive:(BOOL)fromDrive done:(void (^)(DSStats *stats))done {
    DSEngine *engine = [DSEngine new];
    engine.excluded = _settings.excluded;
    engine.mirror = YES;
    engine.dryRun = YES;
    NSString *mac = folder.path, *drive = [_settings destinationFor:folder];
    NSString *from = fromDrive ? drive : mac, *to = fromDrive ? mac : drive;
    dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0), ^{
        DSStats *stats = [engine syncSource:from dest:to relative:@"" recursive:YES];
        dispatch_async(dispatch_get_main_queue(), ^{ done(stats); });
    });
}

- (void)setSourceRoot:(NSString *)path {
    [_settings changeSourceRoot:path];
    [_settings mergeHomeFolders:[self sourceFolder]];
    [self saveSettings];
    [self rebuildWatcher];
    [self changed];
}

- (BOOL)exportSettingsTo:(NSString *)path error:(NSError **)error {
    BOOL ok = [_settings exportTo:path error:error];
    if (ok) [self addLog:[NSString stringWithFormat:L(@"Настройки сохранены: %@"), DSAbbreviate(path)] level:1];
    [self changed];
    return ok;
}

- (BOOL)importSettingsFrom:(NSString *)path error:(NSError **)error {
    DSSettings *imported = [DSSettings importFrom:path error:error];
    if (!imported) return NO;
    [self stop];
    _settings = imported;
    [_settings mergeHomeFolders:[self sourceFolder]];
    [_settings rememberDrive:_settings.destinationRoot];
    [self saveSettings];
    [self rebuildWatcher];
    [self addLog:[NSString stringWithFormat:L(@"Настройки загружены: %@"), DSAbbreviate(path)] level:1];
    _driveWasThere = !_settings.destinationAvailable;
    [self driveChanged];
    return YES;
}

- (NSArray<NSDictionary *> *)drives {
    // Mounted volumes other than the startup disk, then drives used before that are not mounted now.
    NSMutableArray *list = [NSMutableArray array];
    NSMutableSet *seen = [NSMutableSet set];
    NSArray *keys = @[ NSURLVolumeLocalizedNameKey, NSURLVolumeAvailableCapacityKey, NSURLVolumeIsRootFileSystemKey, NSURLVolumeIsBrowsableKey ];
    for (NSURL *url in [NSFileManager.defaultManager mountedVolumeURLsIncludingResourceValuesForKeys:keys options:NSVolumeEnumerationSkipHiddenVolumes]) {
        NSDictionary *v = [url resourceValuesForKeys:keys error:nil];
        if ([v[NSURLVolumeIsRootFileSystemKey] boolValue] || ![url.path hasPrefix:@"/Volumes/"]) continue;
        [list addObject:@{ @"path": url.path, @"name": v[NSURLVolumeLocalizedNameKey] ?: url.lastPathComponent,
                           @"free": v[NSURLVolumeAvailableCapacityKey] ?: @0, @"mounted": @YES }];
        [seen addObject:url.path];
    }
    for (NSString *root in _settings.knownDrives) {
        BOOL inside = NO;
        for (NSString *m in seen) if ([root isEqualToString:m] || [root hasPrefix:[m stringByAppendingString:@"/"]]) inside = YES;
        if (inside) continue;
        [list addObject:@{ @"path": root, @"name": root.lastPathComponent, @"free": @0, @"mounted": @NO }];
    }
    return list;
}

- (void)setAutoSync:(BOOL)on {
    _settings.autoSync = on;
    [self saveSettings];
    if (on && _settings.ready && [_settings destinationAvailable]) [self queueAll:NO];
    [self changed];
}

- (void)setExcludedText:(NSString *)text {
    NSMutableArray *names = [NSMutableArray array];
    for (NSString *part in [text componentsSeparatedByString:@","]) {
        NSString *name = [part stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceCharacterSet];
        if (name.length) [names addObject:name];
    }
    _settings.excluded = names;
    [self saveSettings];
}

// ───────────── the drive ─────────────

- (BOOL)driveName:(NSString **)name free:(long long *)free total:(long long *)total {
    if (![_settings destinationAvailable]) return NO;
    NSURL *url = [NSURL fileURLWithPath:_settings.destinationRoot];
    NSDictionary *v = [url resourceValuesForKeys:@[ NSURLVolumeLocalizedNameKey, NSURLVolumeAvailableCapacityKey, NSURLVolumeTotalCapacityKey ] error:nil];
    if (name) *name = v[NSURLVolumeLocalizedNameKey] ?: _settings.destinationRoot.lastPathComponent;
    if (free) *free = [v[NSURLVolumeAvailableCapacityKey] longLongValue];
    if (total) *total = [v[NSURLVolumeTotalCapacityKey] longLongValue];
    return YES;
}

- (BOOL)existsOnDrive:(DSFolder *)folder {
    BOOL dir = NO;
    return [NSFileManager.defaultManager fileExistsAtPath:[_settings destinationFor:folder] isDirectory:&dir] && dir;
}

// ───────────── login item ─────────────

- (BOOL)launchAtLogin {
    if (@available(macOS 13.0, *)) return SMAppService.mainAppService.status == SMAppServiceStatusEnabled;
    return NO;
}

- (void)setLaunchAtLogin:(BOOL)on {
    if (@available(macOS 13.0, *)) {
        NSError *error;
        BOOL ok = on ? [SMAppService.mainAppService registerAndReturnError:&error] : [SMAppService.mainAppService unregisterAndReturnError:&error];
        if (!ok) [self addLog:[NSString stringWithFormat:L(@"Запуск при входе: %@"), error.localizedDescription] level:2];
        [self changed];
    }
}

// ───────────── full disk access ─────────────

+ (BOOL)hasFullDiskAccess {
    // Started from a terminal that has the access, the app inherits it; DRIVESYNC_NO_ACCESS=1 pretends it has none.
    if (NSProcessInfo.processInfo.environment[@"DRIVESYNC_NO_ACCESS"].length) return NO;
    // The user's TCC database is readable only with Full Disk Access (as in JunkCleanup). Trying it is also what makes
    // macOS put DriveSync in the Full Disk Access list.
    NSString *path = [NSHomeDirectory() stringByAppendingPathComponent:@"Library/Application Support/com.apple.TCC/TCC.db"];
    int fd = open(path.fileSystemRepresentation, O_RDONLY);
    if (fd < 0) return NO;
    close(fd);
    return YES;
}

- (void)noteFullDiskAccess {
    [self addLog:L(@"Полный доступ к диску включён") level:1];
    [self changed];
}

+ (void)registerForFullDiskAccess {
    // Reads that Full Disk Access guards: refused before AppKit starts (main.m), they make tccd list DriveSync under
    // Full Disk Access, switched off, so the user only has to turn it on. Checked on macOS 15: once AppKit runs, the
    // same refusals list nothing. Each of the three is enough on its own; all three for safety.
    [self hasFullDiskAccess];
    NSString *stocks = [NSHomeDirectory() stringByAppendingPathComponent:@"Library/Containers/com.apple.stocks"];
    [NSFileManager.defaultManager contentsOfDirectoryAtPath:stocks error:nil];  // as inket/FullDiskAccess
    int fd = open("/Library/Preferences/com.apple.TimeMachine.plist", O_RDONLY);
    if (fd >= 0) close(fd);
}

+ (void)openFullDiskAccessSettings {
    [self registerForFullDiskAccess];
    [NSWorkspace.sharedWorkspace openURL:[NSURL URLWithString:@"x-apple.systempreferences:com.apple.preference.security?Privacy_AllFiles"]];
}

@end
