namespace DriveSync.Core;

public sealed class LogLine
{
    public DateTime Date { get; init; }
    public string Text { get; init; } = "";
    /// <summary>0 info, 1 success, 2 error.</summary>
    public int Level { get; init; }
}

/// <summary>A drive to pick from: its root, name, free bytes (0 when not connected) and whether it is connected now.</summary>
public sealed record DriveEntry(string Path, string Name, long Free, bool Mounted);

/// <summary>The app's state: settings, the job queue run by Engine on a background task, the watcher, the drive's
/// comings and goings, the log. Safe to call from any thread; events go through the SynchronizationContext it was made on
/// (or are raised directly when there is none).</summary>
public sealed class SyncModel : IDisposable
{
    private sealed class Job
    {
        public string FolderPath = "", Relative = "";
        public bool Recursive, Pull, Manual;
        /// <summary>Once, on request: the target becomes an exact copy of the source (pull: this computer of the drive).</summary>
        public bool Exact;
        /// <summary>The user has seen how much the mirror removes and said yes: an unusually large removal is not held back.</summary>
        public bool AllowMass;
        public string Key => $"{FolderPath}|{Relative}|{(Pull ? 1 : 0)}|{(Exact ? 1 : 0)}";
    }

    private readonly object _gate = new();
    private readonly SynchronizationContext? _context = SynchronizationContext.Current;
    private readonly List<Job> _queue = [];
    private readonly List<LogLine> _log = [];
    private readonly Dictionary<string, Job> _pending = [];
    private Timer? _settleTimer, _fullPassTimer, _driveTimer;
    private Watcher? _watcher;
    private volatile bool _cancel;
    private bool _driveWasThere, _progressPosted, _disposed;
    private string _currentFile = "";
    private long _doneBytes, _totalBytes;

    /// <summary>Seconds of quiet after a change before it is copied.</summary>
    public TimeSpan SettleDelay { get; init; } = TimeSpan.FromSeconds(1.5);
    /// <summary>A full pass while the drive stays connected, for anything the events missed.</summary>
    public TimeSpan FullPassInterval { get; init; } = TimeSpan.FromHours(1);
    /// <summary>How often the drive's presence is checked.</summary>
    public TimeSpan DrivePollInterval { get; init; } = TimeSpan.FromSeconds(3);

    public Settings Settings { get; }
    public bool Running { get; private set; }
    /// <summary>The running job goes drive to Mac.</summary>
    public bool Pulling { get; private set; }
    public Folder? CurrentFolder { get; private set; }
    public string CurrentFile { get { lock (_gate) return _currentFile; } }
    public long DoneBytes { get { lock (_gate) return _doneBytes; } }
    public long TotalBytes { get { lock (_gate) return _totalBytes; } }
    public long SessionCopied { get; private set; }
    public long SessionBytes { get; private set; }

    public event Action? Changed;
    public event Action? ProgressChanged;

    public SyncModel(Settings? settings = null)
    {
        Settings = settings ?? Settings.Load();
        Settings.MergeHomeFolders(SourceFolder);
    }

    /// <summary>The folder whose subfolders are offered; DRIVESYNC_HOME stands in for the profile (screenshots, tests).</summary>
    public static string HomeFolder
    {
        get
        {
            var env = Environment.GetEnvironmentVariable("DRIVESYNC_HOME");
            return !string.IsNullOrEmpty(env) ? env : Platform.HomeFolder;
        }
    }

    /// <summary>The folder whose subfolders are offered now: the one chosen in Settings, else <see cref="HomeFolder"/>.</summary>
    public string SourceFolder => Settings.EffectiveSourceRoot;

    /// <summary>Newest first, at most 500.</summary>
    public IReadOnlyList<LogLine> Log { get { lock (_gate) return _log.ToArray(); } }

    public IReadOnlySet<string> QueuedPaths { get { lock (_gate) return _queue.Select(j => j.FolderPath).ToHashSet(); } }

    /// <summary>Files the drive has newer, over all ticked folders.</summary>
    public long DriveNewerTotal { get { lock (_gate) return Settings.Folders.Where(f => f.Enabled).Sum(f => f.DriveNewerCount); } }

    /// <summary>Nothing running, queued or waiting to settle.</summary>
    public bool IsIdle { get { lock (_gate) return !Running && _queue.Count == 0 && _pending.Count == 0; } }

    public async Task<bool> WaitIdleAsync(TimeSpan timeout)
    {
        var end = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < end)
        {
            if (IsIdle) return true;
            await Task.Delay(20);
        }
        return IsIdle;
    }

    private void Raise(Action? handler)
    {
        if (handler == null) return;
        if (_context != null) _context.Post(_ => handler(), null);
        else handler();
    }

    private void RaiseChanged() => Raise(Changed);

    private void AddLog(string text, int level)
    {
        _log.Insert(0, new LogLine { Date = DateTime.Now, Text = text, Level = level });
        if (_log.Count > 500) _log.RemoveAt(_log.Count - 1);
    }

    public void ClearLog()
    {
        lock (_gate) _log.Clear();
        RaiseChanged();
    }

    // ───────────── lifecycle ─────────────

    public void Start()
    {
        lock (_gate)
        {
            SaveSettings();
            _fullPassTimer = new Timer(_ =>
            {
                lock (_gate)
                    if (!_disposed && Settings.AutoSync && Settings.Ready && !Running && Settings.DestinationAvailable) QueueAll(false);
            }, null, FullPassInterval, FullPassInterval);
            _driveTimer = new Timer(_ =>
            {
                var listChanged = false;
                lock (_gate)
                {
                    if (_disposed) return;
                    DriveChanged();
                    listChanged = RefreshSourceFoldersLocked();
                }
                if (listChanged) RaiseChanged();
            }, null, DrivePollInterval, DrivePollInterval);
            RebuildWatcher();
            _driveWasThere = Settings.DestinationAvailable;
            var name = Path.GetFileName(Settings.DestinationRoot.TrimEnd('/', '\\'));
            if (_driveWasThere)
            {
                AddLog(Loc.F("Диск %@ подключён", name), 0);
                if (Settings.AutoSync && Settings.Ready) QueueAll(false);
            }
            else if (Settings.DestinationRoot.Length == 0) AddLog(Loc.L("Диск не выбран: выберите папку на внешнем диске"), 0);
            else AddLog(Loc.F("Диск %@ не подключён — жду", name), 0);
            if (!Settings.Ready) AddLog(Loc.L("Выберите папки, место и режим каждой, затем нажмите «Начать синхронизацию»"), 0);
        }
        RaiseChanged();
    }

    /// <summary>The drive came or went (or the destination changed): log it, start a full pass or stop.</summary>
    private void DriveChanged()
    {
        var there = Settings.DestinationAvailable;
        if (there == _driveWasThere) return;
        _driveWasThere = there;
        RebuildWatcher();   // folders mirrored from the drive are watched there
        var name = Path.GetFileName(Settings.DestinationRoot.TrimEnd('/', '\\'));
        if (there)
        {
            AddLog(Loc.F("Диск %@ подключён", name), 0);
            if (Settings.AutoSync && Settings.Ready) QueueAll(false);
        }
        else
        {
            AddLog(Loc.F("Диск %@ отключён", name), 2);
            Stop();
        }
        RaiseChanged();
    }

    public void SaveSettings() => Settings.Save();

    // ───────────── watching ─────────────

    private void RebuildWatcher()
    {
        _watcher?.Stop();
        var paths = new List<string>();
        foreach (var f in Settings.Folders)
            if (f.Enabled && WatchedPath(f) is { } p) paths.Add(p);
        _watcher = new Watcher(paths, Noticed, _context);
    }

    /// <summary>What is watched for a folder: the one worked in. A folder mirrored from the drive is watched on the drive (null while it is away).</summary>
    private string? WatchedPath(Folder f)
    {
        if (!(f.Mirror && f.MirrorFromDrive)) return f.Path;
        return Settings.DestinationAvailable ? Settings.DestinationFor(f) : null;
    }

    private static bool IsAtOrInside(string path, string root) =>
        path.Equals(root, Platform.PathComparison) ||
        path.StartsWith(root.TrimEnd('/', '\\') + Path.DirectorySeparatorChar, Platform.PathComparison) ||
        path.StartsWith(root.TrimEnd('/', '\\') + "/", Platform.PathComparison);

    private void Noticed(string path, bool recursive)
    {
        lock (_gate)
        {
            if (_disposed || !(Settings.AutoSync && Settings.Ready)) return;
            Folder? folder = null;
            string root = "";
            foreach (var f in Settings.Folders)
            {
                if (!f.Enabled || WatchedPath(f) is not { } watched || !IsAtOrInside(path, watched)) continue;
                folder = f;
                root = watched;
                break;
            }
            if (folder == null) return;
            var relative = path.Length > root.Length ? path[(root.TrimEnd('/', '\\').Length + 1)..] : "";
            var probe = new Engine { Excluded = Settings.Excluded };
            foreach (var part in relative.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries))
                if (probe.IsExcludedName(part)) return;
            var job = new Job { FolderPath = folder.Path, Relative = relative, Recursive = recursive };
            if (_pending.TryGetValue(job.Key, out var old)) old.Recursive = old.Recursive || recursive;
            else _pending[job.Key] = job;
            _settleTimer?.Dispose();
            _settleTimer = new Timer(_ => { lock (_gate) if (!_disposed) FlushPending(); }, null, SettleDelay, Timeout.InfiniteTimeSpan);
        }
    }

    private void FlushPending()
    {
        if (!Settings.DestinationAvailable)
        {
            _pending.Clear();
            return;
        }
        foreach (var job in _pending.Values.ToList()) Enqueue(job);
        _pending.Clear();
        Pump();
    }

    // ───────────── the queue ─────────────

    private void Enqueue(Job job)
    {
        foreach (var queued in _queue)
        {
            // A whole pass of the folder already waiting covers anything inside it.
            if (!job.Pull && !queued.Pull && !job.Exact && queued.FolderPath == job.FolderPath && queued.Recursive && queued.Relative.Length == 0)
            {
                queued.AllowMass = queued.AllowMass || (job.AllowMass && !queued.Exact);
                return;
            }
            if (queued.Key == job.Key)
            {
                queued.Recursive = queued.Recursive || job.Recursive;
                return;
            }
        }
        _queue.Add(job);
    }

    public void SyncAll()
    {
        lock (_gate)
        {
            // The first press after setting up is the start: until then nothing is copied by itself.
            if (!Settings.Ready)
            {
                Settings.Ready = true;
                SaveSettings();
                RebuildWatcher();
                AddLog(Loc.L("Синхронизация начата"), 1);
            }
            QueueAll(true);
        }
    }

    private void QueueAll(bool manual)
    {
        if (manual) _askedMass.Clear();   // a pass the user asked for may ask them again
        if (!Settings.DestinationAvailable)
        {
            AddLog(Loc.F("Диск %@ не подключён", Settings.DestinationRoot), 2);
            RaiseChanged();
            return;
        }
        var n = 0;
        foreach (var f in Settings.Folders)
        {
            if (!f.Enabled) continue;
            Enqueue(new Job { FolderPath = f.Path, Relative = "", Recursive = true, Manual = manual });
            n++;
        }
        if (n == 0) AddLog(Loc.L("Ни одна папка не выбрана"), 0);
        Pump();
        RaiseChanged();
    }

    public void SyncFolder(Folder folder) => SyncFolder(folder, false);

    /// <summary>The user's yes to MassTrashHeld: a whole pass of the folder that moves the extras to the trash however many there are.</summary>
    public void TrashHeldExtras(Folder folder) => SyncFolder(folder, true);

    /// <summary>A mirror pass found unusually many files to remove (most of the copy, or all of it with the source empty) and left
    /// them: the app asks the user, once per folder until they start a pass themselves. The stats have ExtraCount, ExtraBytes and
    /// the first ExtraPaths. On yes: TrashHeldExtras.</summary>
    public event Action<Folder, Stats>? MassTrashHeld;

    /// <summary>The question MassTrashHeld puts to the user: its title, its text and the name of the button that says yes.</summary>
    public (string Title, string Text, string Confirm) MassTrashQuestion(Folder folder, Stats stats)
    {
        var fromDrive = folder.Mirror && folder.MirrorFromDrive;
        var side = fromDrive ? SourceVolume(folder) : DriveVolume;
        var origin = fromDrive ? Settings.DestinationFor(folder) : folder.Path;
        return (Loc.F("Убрать в корзину %lld файлов из копии «%@»?", stats.ExtraCount, folder.Name),
            Loc.F("Зеркало нашло на %@ %lld файлов (%@), которых нет в папке %@. Это большая часть копии — так бывает и когда исходная папка недоступна или опустела по ошибке. Пока вы не решите, копия остаётся как есть.",
                side, stats.ExtraCount, Loc.FormatBytes(stats.ExtraBytes), Loc.Abbreviate(origin)),
            Loc.L("Убрать в корзину"));
    }

    private readonly HashSet<string> _askedMass = [];

    private void SyncFolder(Folder folder, bool allowMass)
    {
        lock (_gate)
        {
            _askedMass.Remove(folder.Path);   // a pass the user asked for may ask them again
            if (!Settings.DestinationAvailable)
            {
                AddLog(Loc.F("Диск %@ не подключён", Settings.DestinationRoot), 2);
                RaiseChanged();
                return;
            }
            Enqueue(new Job { FolderPath = folder.Path, Relative = "", Recursive = true, Manual = true, AllowMass = allowMass });
            Pump();
        }
        RaiseChanged();
    }

    /// <summary>Drive to Mac for one folder: what the drive has and this computer lacks or has older. Replaced files go to the trash.</summary>
    public void PullFolder(Folder folder)
    {
        lock (_gate)
        {
            if (!Settings.DestinationAvailable) return;
            Enqueue(new Job { FolderPath = folder.Path, Relative = "", Recursive = true, Pull = true });
            Pump();
        }
        RaiseChanged();
    }

    /// <summary>Once: one side becomes an exact copy of the other; what the target had extra or different goes to its trash.
    /// <paramref name="fromDrive"/>: this computer becomes like the drive, else the drive becomes like this computer.</summary>
    public void MakeExact(Folder folder, bool fromDrive)
    {
        lock (_gate)
        {
            if (!Settings.DestinationAvailable) return;
            Enqueue(new Job { FolderPath = folder.Path, Relative = "", Recursive = true, Pull = fromDrive, Exact = true, Manual = true });
            Pump();
        }
        RaiseChanged();
    }

    /// <summary>The differences between the folder and its copy on the drive, changing nothing: one dry run of "make the drive like
    /// this computer". PlannedItems say what only this side has or differs (Newer: the drive has it; TargetNewer: its version is newer;
    /// TargetSize), ExtraPaths what only the drive has. Continues on the caller's context.</summary>
    public Task<Stats> Compare(Folder folder)
    {
        var engine = new Engine { Excluded = Settings.Excluded.ToList(), Mirror = true, DryRun = true };
        var mac = folder.Path;
        string drive;
        lock (_gate) drive = Settings.DestinationFor(folder);
        return Task.Run(() => engine.SyncSource(mac, drive, "", true));
    }

    /// <summary>What turning mirror on would do now, without doing it: extras on the drive, versions replaced.</summary>
    public Task<Stats> PreviewMirror(Folder folder) => PreviewMirror(folder, false);

    /// <summary>The same for either direction: <paramref name="fromDrive"/>, the extras are on this computer and the drive's versions replace its own.</summary>
    public Task<Stats> PreviewMirror(Folder folder, bool fromDrive)
    {
        var engine = new Engine { Excluded = Settings.Excluded.ToList(), Mirror = true, DryRun = true };
        var mac = folder.Path;
        string drive;
        lock (_gate) drive = Settings.DestinationFor(folder);
        var (from, to) = fromDrive ? (drive, mac) : (mac, drive);
        return Task.Run(() => engine.SyncSource(from, to, "", true));
    }

    /// <summary>The name of the volume holding <paramref name="path"/>: "C:", "Macintosh HD", "9100PRO" (see <see cref="Platform.VolumeName"/>).</summary>
    public static string VolumeName(string path) => Platform.VolumeName(path);
    /// <summary>The volume of the folder on this computer.</summary>
    public string SourceVolume(Folder folder) => VolumeName(folder.Path);
    /// <summary>The volume of the drive (the word "Drive" while none is chosen).</summary>
    public string DriveVolume
    {
        get
        {
            string root;
            lock (_gate) root = Settings.DestinationRoot;
            if (root.Length == 0) return Loc.L("Диск");
            // Both sides on one volume (a folder used as the drive): the drive side is named by its folder.
            var name = VolumeName(root);
            return name == HomeVolume && Path.GetFileName(root.TrimEnd('/', '\\')) is { Length: > 0 } folder ? folder : name;
        }
    }
    /// <summary>The volume of the folder the subfolders are offered from.</summary>
    public string HomeVolume => VolumeName(SourceFolder);

    public void Stop()
    {
        lock (_gate)
        {
            var had = Running || _queue.Count > 0;
            _queue.Clear();
            _pending.Clear();
            _cancel = true;
            if (had) AddLog(Loc.L("Остановлено"), 0);
        }
        RaiseChanged();
    }

    private Folder? FolderForPath(string path) => Settings.Folders.FirstOrDefault(f => f.Path == path);

    private void Pump()
    {
        while (!Running && _queue.Count > 0)
        {
            var job = _queue[0];
            _queue.RemoveAt(0);
            var folder = FolderForPath(job.FolderPath);
            if (folder == null || (!folder.Enabled && !job.Pull && !job.Exact) || !Settings.DestinationAvailable) continue;
            Start(job, folder);
        }
    }

    private void Start(Job job, Folder folder)
    {
        Running = true;
        Pulling = job.Pull;
        _cancel = false;
        CurrentFolder = folder;
        _currentFile = "";
        _doneBytes = _totalBytes = 0;
        var whole = job.Recursive && job.Relative.Length == 0;
        if (job.Pull) AddLog(Loc.F("%@: забираю с %@ на %@", folder.Name, DriveVolume, SourceVolume(folder)), 0);
        RaiseChanged();

        Engine Make() => new()
        {
            Excluded = Settings.Excluded.ToList(),
            IsCancelled = () => _cancel,
            Progress = ProgressFile,
        };
        var push = Make();
        var pull = Make();
        // Room to leave on the drive: 512 MB, or 5 % of a small one.
        var total = DriveDetails()?.Total ?? 0;
        if (total > 0) push.ReserveBytes = Math.Min(push.ReserveBytes, total / 20);
        // Drive to Mac: the Mac wins ties, and a Mac file that gets replaced goes to the trash. Either way a drive copy
        // with the Mac's bytes but another time gets the Mac's time.
        push.FixTargetTimes = true;
        // A mirror: the drive's copy is made this computer's; what goes is kept in the trash.
        push.Mirror = folder.Mirror || (job.Exact && !job.Pull);
        push.TrashReplaced = push.Mirror;
        // An exact copy is asked for from the comparison, which lists what goes; a mirror's own passes ask before a removal
        // that looks like a lost source.
        push.AllowMassTrash = pull.AllowMassTrash = job.Exact || job.AllowMass;
        pull.Mirror = job.Exact && job.Pull;
        pull.SourceWinsTies = false;
        pull.TrashReplaced = true;
        pull.FixSourceTimes = true;
        // A folder mirrored from the drive: every pass goes drive → computer, the drive wins, the computer's extras go to the trash.
        var fromDrive = folder.Mirror && folder.MirrorFromDrive && !job.Exact && !job.Pull;
        if (fromDrive)
        {
            pull.Mirror = true;
            pull.SourceWinsTies = true;
            pull.FixSourceTimes = false;   // the drive is the original: the computer's copy takes its times
            pull.FixTargetTimes = true;
        }
        var mac = folder.Path;
        var drive = Settings.DestinationFor(folder);
        Task.Run(() =>
        {
            Stats stats;
            Stats? check = null;
            try
            {
                stats = fromDrive ? pull.SyncSource(drive, mac, job.Relative, job.Recursive)
                    : job.Pull ? pull.SyncSource(drive, mac, "", true) : push.SyncSource(mac, drive, job.Relative, job.Recursive);
                // After a whole pass either way: what does the drive still have that this computer lacks or has older?
                // A mirror has nothing newer on the drive by definition: its pass makes the drive equal.
                if ((whole || job.Pull) && !folder.Mirror && !stats.Cancelled && Directory.Exists(drive))
                {
                    pull.DryRun = true;
                    pull.Mirror = false;
                    pull.Progress = null;
                    check = pull.SyncSource(drive, mac, "", true);
                }
            }
            catch (Exception ex)
            {
                stats = new Stats();
                stats.Errors.Add(ex.Message);
            }
            Finished(job, folder, stats, check, whole);
        });
    }

    private void ProgressFile(string file, long done, long total)
    {
        // Called on the worker: keep the newest numbers, announce at most five times a second.
        lock (_gate)
        {
            _currentFile = file;
            _doneBytes = done;
            _totalBytes = total;
            if (_progressPosted) return;
            _progressPosted = true;
        }
        _ = Task.Delay(200).ContinueWith(_ =>
        {
            lock (_gate) _progressPosted = false;
            Raise(ProgressChanged);
        });
    }

    private void Finished(Job job, Folder folder, Stats stats, Stats? check, bool whole)
    {
        lock (_gate)
        {
            Running = false;
            Pulling = false;
            CurrentFolder = null;
            _currentFile = "";
            SessionCopied += stats.Copied;
            SessionBytes += stats.BytesCopied;
            var where = job.Relative.Length > 0 ? Path.Combine(folder.Name, job.Relative) : folder.Name;
            var source = SourceVolume(folder);
            var drive = DriveVolume;
            if (folder.Mirror && folder.MirrorFromDrive && !job.Exact && !job.Pull)
            {
                if (stats.Copied > 0 || stats.TrashedPaths.Count > 0)
                    AddLog(Loc.F("%@: %@ → %@ — скопировано %lld (%@), в корзину %lld", where, drive, source, stats.Copied,
                        Loc.FormatBytes(stats.BytesCopied), (long)stats.TrashedPaths.Count), 1);
                else if (whole && job.Manual && !stats.Cancelled && stats.Errors.Count == 0)
                    AddLog(Loc.F("%@: на %@ уже всё как на %@", folder.Name, source, drive), 1);
            }
            else if (job.Exact)
                AddLog(Loc.F("%@: на %@ теперь точная копия с %@ — скопировано %lld, в корзину %lld",
                    folder.Name, job.Pull ? source : drive, job.Pull ? drive : source, stats.Copied, (long)stats.TrashedPaths.Count),
                    stats.Errors.Count > 0 ? 2 : 1);
            else if (job.Pull)
                AddLog(Loc.F("%@: на %@ забрано %lld (%@)", folder.Name, source, stats.Copied, Loc.FormatBytes(stats.BytesCopied)), stats.Copied > 0 ? 1 : 0);
            else if (stats.Copied == 1)
                AddLog($"{folder.Name}: {Loc.Abbreviate(stats.CopiedPaths[0])} ({Loc.FormatBytes(stats.BytesCopied)})", 1);
            else if (stats.Copied > 0)
                AddLog(Loc.F("%@: скопировано %lld (%@)", where, stats.Copied, Loc.FormatBytes(stats.BytesCopied)), 1);
            else if (whole && job.Manual && !stats.Cancelled && stats.Errors.Count == 0)
                AddLog(Loc.F("%@: всё уже на диске (%lld файлов)", folder.Name, stats.Unchanged), 1);
            if (folder.Mirror && !folder.MirrorFromDrive && !job.Pull && !job.Exact && stats.TrashedPaths.Count > 0)
                AddLog(Loc.F("%@: зеркало — в корзину на %@ отправлено %lld", where, drive, (long)stats.TrashedPaths.Count), 1);
            if (stats.ExtrasHeld && _askedMass.Add(folder.Path))   // asked once; again after the next pass the user starts
            {
                AddLog(Loc.F("%@: зеркало оставило на %@ %lld файлов (%@), которых нет в источнике — так много убирается только после подтверждения",
                    folder.Name, folder.Mirror && folder.MirrorFromDrive ? source : drive, stats.ExtraCount, Loc.FormatBytes(stats.ExtraBytes)), 2);
                var handler = MassTrashHeld;
                if (handler != null) Raise(() => handler(folder, stats));
            }
            if (folder.Mirror)
            {
                folder.DriveNewerCount = folder.DriveNewerBytes = 0;
                folder.DriveNewerItems = [];
            }
            if (whole && stats.SkippedCloud > 0)
                AddLog(Loc.F("%@: пропущено %lld файлов iCloud, не скачанных на %@", folder.Name, stats.SkippedCloud, source), 0);
            var shown = 0;
            foreach (var error in stats.Errors)
            {
                if (shown++ == 20)
                {
                    AddLog(Loc.F("%@: и ещё ошибок — %lu", folder.Name, stats.Errors.Count - 20), 2);
                    break;
                }
                AddLog(error, 2);
            }
            if (check != null)
            {
                var was = folder.DriveNewerCount > 0;
                folder.DriveNewerCount = check.PlannedCount;
                folder.DriveNewerBytes = check.PlannedBytes;
                folder.DriveNewerItems = check.PlannedItems.ToList();
                if (check.PlannedCount > 0 && (!was || job.Pull))
                    AddLog(Loc.F("%@: на %@ есть новее, чем на %@ — %lld (%@)", folder.Name, drive, source, check.PlannedCount, Loc.FormatBytes(check.PlannedBytes)), 0);
            }
            if (!stats.Cancelled && !job.Pull)
            {
                folder.LastSync = DateTime.UtcNow;
                if (whole)
                {
                    folder.LastCopied = stats.Copied;
                    folder.LastErrors = stats.Errors.Count;
                    folder.LastErrorList = stats.Errors.Take(50).ToList();
                }
                else
                {
                    folder.LastCopied += stats.Copied;
                    if (stats.Errors.Count > 0)
                    {
                        var all = folder.LastErrorList.Concat(stats.Errors).ToList();
                        folder.LastErrorList = all.Take(50).ToList();
                        folder.LastErrors = all.Count;
                    }
                }
            }
            SaveSettings();
            Pump();
        }
        RaiseChanged();
    }

    // ───────────── settings ─────────────

    public void SetFolderEnabled(Folder folder, bool enabled)
    {
        lock (_gate)
        {
            folder.Enabled = enabled;
            SaveSettings();
            RebuildWatcher();
            if (enabled && Settings.AutoSync && Settings.Ready && Settings.DestinationAvailable) SyncFolderLocked(folder);
            if (!enabled)
            {
                _queue.RemoveAll(j => j.FolderPath == folder.Path);
                if (CurrentFolder == folder) _cancel = true;
            }
        }
        RaiseChanged();
    }

    private void SyncFolderLocked(Folder folder, bool allowMass = false)
    {
        _askedMass.Remove(folder.Path);
        Enqueue(new Job { FolderPath = folder.Path, Relative = "", Recursive = true, Manual = true, AllowMass = allowMass });
        Pump();
    }

    public void AddFolder(string path)
    {
        lock (_gate)
        {
            var existing = Settings.Folders.FirstOrDefault(f => f.Path == path);
            if (existing != null)
            {
                SetFolderEnabled(existing, true);
                return;
            }
            var f = new Folder { Path = path, Custom = true };
            Settings.Folders.Add(f);
            Settings.MergeHomeFolders(SourceFolder);
            SetFolderEnabled(f, true);
        }
    }

    /// <summary>The list follows the source folder as it is now: new subfolders appear, unticked ones that are gone leave.</summary>
    public void RefreshSourceFolders()
    {
        bool changed;
        lock (_gate) changed = RefreshSourceFoldersLocked();
        if (changed) RaiseChanged();
    }

    private bool RefreshSourceFoldersLocked()
    {
        var before = Settings.Folders.Select(f => f.Path).ToList();
        Settings.MergeHomeFolders(SourceFolder);
        if (before.SequenceEqual(Settings.Folders.Select(f => f.Path))) return false;
        SaveSettings();
        RebuildWatcher();
        return true;
    }

    public void RemoveFolder(Folder folder)
    {
        lock (_gate)
        {
            // Added by hand, or gone from this computer: it can leave the list.
            if (!folder.Custom && Directory.Exists(folder.Path)) return;
            if (CurrentFolder == folder) _cancel = true;
            Settings.Folders.Remove(folder);
            SaveSettings();
            RebuildWatcher();
        }
        RaiseChanged();
    }

    public void SetDestination(string path)
    {
        Stop();
        lock (_gate)
        {
            Settings.DestinationRoot = path;
            Settings.RememberDrive(path);
            SaveSettings();
            _driveWasThere = !Settings.DestinationAvailable;
            DriveChanged();
        }
    }

    /// <summary>Where a folder lands on the drive, relative to its root; null or empty: the root plus the folder's own name.</summary>
    public void SetFolderDestination(Folder folder, string? relative)
    {
        lock (_gate)
        {
            folder.Destination = relative ?? "";
            folder.DriveNewerCount = folder.DriveNewerBytes = 0;
            folder.DriveNewerItems = [];
            SaveSettings();
            if (folder.Enabled && Settings.AutoSync && Settings.Ready && Settings.DestinationAvailable) SyncFolderLocked(folder);
        }
        RaiseChanged();
    }

    /// <summary><paramref name="path"/> relative to the drive's root ('/' separated), or null when it is not inside it.</summary>
    public string? RelativeDestination(string path)
    {
        string rootPath;
        lock (_gate) rootPath = Settings.DestinationRoot;
        if (rootPath.Length == 0) return null;
        var root = Platform.Canonical(rootPath).TrimEnd('/', '\\');
        var p = Platform.Canonical(path);
        foreach (var sep in new[] { '/', '\\' })
            if (p.StartsWith(root + sep, Platform.PathComparison) && p.Length > root.Length + 1) return p[(root.Length + 1)..].Replace('\\', '/');
        return null;
    }

    /// <summary>Mirror on or off, keeping the direction it has.</summary>
    public void SetFolderMirror(Folder folder, bool on) => SetFolderMirror(folder, on, folder.MirrorFromDrive);

    /// <summary>Mirror one way: this computer to the drive, or (<paramref name="fromDrive"/>) the drive to this computer, watched on the drive.</summary>
    public void SetFolderMirror(Folder folder, bool on, bool fromDrive)
    {
        lock (_gate)
        {
            folder.Mirror = on;
            folder.MirrorFromDrive = on && fromDrive;
            SaveSettings();
            RebuildWatcher();
            if (on)
            {
                string from = fromDrive ? DriveVolume : SourceVolume(folder), to = fromDrive ? SourceVolume(folder) : DriveVolume;
                AddLog(Loc.F("%@: зеркало %@ → %@ включено", folder.Name, from, to), 0);
            }
            // Turned on from the preview that lists what goes: that is the user's yes for the first pass.
            if (folder.Enabled && Settings.AutoSync && Settings.Ready && Settings.DestinationAvailable) SyncFolderLocked(folder, allowMass: on);
        }
        RaiseChanged();
    }

    /// <summary>The folder whose subfolders are offered; unticked suggestions of the old one leave, ticked ones stay.</summary>
    public void SetSourceRoot(string path)
    {
        lock (_gate)
        {
            Settings.ChangeSourceRoot(path);
            Settings.MergeHomeFolders(SourceFolder);
            SaveSettings();
            RebuildWatcher();
        }
        RaiseChanged();
    }

    /// <summary>Writes the portable settings file (home paths as "~/…", no per-pass results). Throws when it cannot be written.</summary>
    public void ExportSettings(string path)
    {
        Settings.Export(path);
        lock (_gate) AddLog(Loc.F("Настройки сохранены: %@", Loc.Abbreviate(path)), 1);
        RaiseChanged();
    }

    /// <summary>Replaces the settings with a file's: stops the work, adds the source folder's folders, remembers the drive, saves.
    /// Throws InvalidDataException (message: the key "Это не файл настроек DriveSync") for a file that is not DriveSync settings.</summary>
    public void ImportSettings(string path)
    {
        var imported = Settings.Import(path);
        Stop();
        lock (_gate)
        {
            Settings.ReplaceWith(imported);
            Settings.MergeHomeFolders(SourceFolder);
            Settings.RememberDrive(Settings.DestinationRoot);
            SaveSettings();
            RebuildWatcher();
            AddLog(Loc.F("Настройки загружены: %@", Loc.Abbreviate(path)), 1);
            _driveWasThere = !Settings.DestinationAvailable;
            DriveChanged();
        }
        RaiseChanged();
    }

    public void SetAutoSync(bool on)
    {
        lock (_gate)
        {
            Settings.AutoSync = on;
            SaveSettings();
            if (on && Settings.Ready && Settings.DestinationAvailable) QueueAll(true);
        }
        RaiseChanged();
    }

    public void SetExcludedText(string text)
    {
        lock (_gate)
        {
            Settings.Excluded = text.Split(',').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
            SaveSettings();
        }
    }

    // ───────────── the drive ─────────────

    private VolumeDetails? DriveDetails() => Settings.DestinationAvailable ? Platform.VolumeInfo(Settings.DestinationRoot) : null;

    /// <summary>What the drive offers: name, free and total bytes. Null when it is not connected.</summary>
    public VolumeDetails? DriveName()
    {
        if (!Settings.DestinationAvailable) return null;
        return Platform.VolumeInfo(Settings.DestinationRoot) ??
               new VolumeDetails(Path.GetFileName(Settings.DestinationRoot.TrimEnd('/', '\\')), 0, 0);
    }

    private static bool IsInside(string path, string root) =>
        path.Equals(root, Platform.PathComparison) || path.StartsWith(root.TrimEnd('/', '\\') + Path.DirectorySeparatorChar, Platform.PathComparison);

    /// <summary>Connected external drives (not the system's), then the known drives that are not connected now.</summary>
    public IReadOnlyList<DriveEntry> Drives()
    {
        var list = new List<DriveEntry>();
        var mounted = new List<string>();
        try
        {
            var system = OperatingSystem.IsWindows() ? Path.GetPathRoot(Environment.SystemDirectory) : "/";
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    var mount = d.RootDirectory.FullName;
                    if (!d.IsReady || string.Equals(mount, system, Platform.PathComparison)) continue;
                    if (OperatingSystem.IsWindows()) { if (d.DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Network)) continue; }
                    else if (OperatingSystem.IsMacOS()) { if (!mount.StartsWith("/Volumes/", StringComparison.Ordinal)) continue; }
                    else if (!(mount.StartsWith("/media/", StringComparison.Ordinal) || mount.StartsWith("/run/media/", StringComparison.Ordinal) ||
                               mount.StartsWith("/mnt/", StringComparison.Ordinal))) continue;
                    var info = Platform.VolumeInfo(mount);
                    var name = info?.Name ?? mount;
                    list.Add(new DriveEntry(mount, name, d.AvailableFreeSpace, true));
                    mounted.Add(mount);
                }
                catch { /* a drive that cannot be read is not offered */ }
            }
        }
        catch { /* no drive list: only the known ones */ }
        string[] known;
        lock (_gate) known = Settings.KnownDrives.ToArray();
        foreach (var root in known)
        {
            if (mounted.Any(m => IsInside(root, m))) continue;
            var name = Path.GetFileName(root.TrimEnd('/', '\\'));
            list.Add(new DriveEntry(root, name.Length > 0 ? name : root, 0, false));
        }
        return list;
    }

    /// <summary>The folder's copy exists on the drive.</summary>
    public bool ExistsOnDrive(Folder folder) => Directory.Exists(Settings.DestinationFor(folder));

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _cancel = true;
            _settleTimer?.Dispose();
            _fullPassTimer?.Dispose();
            _driveTimer?.Dispose();
            _watcher?.Stop();
        }
    }
}
