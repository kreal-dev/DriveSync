namespace DriveSync.Core;

/// <summary>The result of one pass.</summary>
public sealed class Stats
{
    public long Scanned, Copied, BytesCopied, Unchanged, SkippedCloud;
    /// <summary>Files the target has in a newer version: left alone.</summary>
    public long TargetNewer;
    /// <summary>Copies with the same bytes whose times differed, given the right time.</summary>
    public long TimesFixed;
    /// <summary>What the pass would copy (all of it on a dry run).</summary>
    public long PlannedCount, PlannedBytes;
    /// <summary>Of those, how many replace a file the target has.</summary>
    public long ReplacedCount;
    public List<string> PlannedPaths { get; } = [];
    /// <summary>The same first 200 with size and kind.</summary>
    public List<DriveItem> PlannedItems { get; } = [];
    public List<string> Errors { get; } = [];
    public List<string> CopiedPaths { get; } = [];
    /// <summary>Where replaced target files went.</summary>
    public List<string> TrashedPaths { get; } = [];
    /// <summary>Mirror: what the target has that the source lacks (files, and whole folders as one entry): moved to the trash or,
    /// on a dry run, only counted. Count of files, their bytes, the first 200 paths ("name/" for a folder).</summary>
    public long ExtraCount, ExtraBytes;
    public List<string> ExtraPaths { get; } = [];
    /// <summary>Mirror: the extras were left where they are because there are unusually many (see Engine.AllowMassTrash): the user is asked first.</summary>
    public bool ExtrasHeld;
    public bool Cancelled;
}

/// <summary>The one-way copy engine: new and newer files go from source to target. Nothing on the target is ever
/// deleted, except the engine's own temporary file; a file that gets replaced goes to the trash, and only with TrashReplaced.
/// With Mirror the source wins every difference and what the target has extra goes to the trash too.</summary>
public sealed class Engine
{
    private const int Chunk = 4 << 20;
    private const long Floor1980 = 315619200;

    private static readonly HashSet<string> BuiltIn = new(StringComparer.Ordinal)
    {
        ".DS_Store", ".localized", ".Trash", ".Trashes", ".Spotlight-V100", ".fseventsd", ".TemporaryItems",
        ".DocumentRevisions-V100", "Icon\r", ".com.apple.timemachine.donotpresent", Trash.OwnFolderName,
    };

    /// <summary>Names never copied, on top of the built-in ones.</summary>
    public IReadOnlyList<string> Excluded { get; set; } = [];
    public Func<bool>? IsCancelled { get; set; }
    /// <summary>(file, doneBytes, totalBytes)</summary>
    public Action<string, long, long>? Progress { get; set; }
    /// <summary>Bytes to keep free on the target.</summary>
    public long ReserveBytes { get; set; } = 512L << 20;
    /// <summary>Only work out what would be copied.</summary>
    public bool DryRun { get; set; }
    /// <summary>Same time (±2 s) but a different size: copy anyway. On for Mac to drive; off for drive to Mac, where the Mac wins.</summary>
    public bool SourceWinsTies { get; set; } = true;
    /// <summary>A target file that gets replaced goes to the trash first.</summary>
    public bool TrashReplaced { get; set; }
    /// <summary>The source wins every difference: its version replaces the target's even if that is newer (to the trash with
    /// TrashReplaced), and what the target has that the source lacks goes to the trash after the copy. A dry run only counts.</summary>
    public bool Mirror { get; set; }
    /// <summary>Mirror moves extras to the trash even when they are most of the copy. Off (the default): a pass that would remove
    /// 50 files or more and over half of what the target has, or anything at all while the source folder is empty, leaves them
    /// and sets Stats.ExtrasHeld. A source that went away looks exactly like that.</summary>
    public bool AllowMassTrash { get; set; }
    /// <summary>Tests: stands in for asking the file system whether the source has a path.</summary>
    internal Func<string, Presence>? ProbeSource { get; set; }
    /// <summary>Same bytes, other times: give the target the source's time.</summary>
    public bool FixTargetTimes { get; set; }
    /// <summary>Same bytes, other times: give the source the target's time (the drive to Mac pass). Never set both.</summary>
    public bool FixSourceTimes { get; set; }

    public bool IsExcludedName(string name)
    {
        if (BuiltIn.Contains(name) || name.StartsWith("._", StringComparison.Ordinal) || name.StartsWith(".dsync-tmp-", StringComparison.Ordinal) ||
            name.StartsWith(".Trash-", StringComparison.Ordinal)) return true;   // a volume's trash folders are nobody's data
        foreach (var pattern in Excluded)
        {
            if (pattern.StartsWith('*')) { if (name.EndsWith(pattern[1..], StringComparison.Ordinal)) return true; }
            else if (name == pattern) return true;
        }
        return false;
    }

    private bool Cancelled() => IsCancelled?.Invoke() == true;

    private static string Err(string path, string message) => $"{Loc.Abbreviate(path)} — {message}";

    /// <summary>exFAT and FAT keep no time before 1 January 1980: an older one comes back as that day.
    /// Times before 2 January 1980 UTC compare as equal to each other.</summary>
    public static long Comparable(long t) => t < Floor1980 ? Floor1980 : t;

    private static long Seconds(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds();

    private static FileAttributes? Attributes(string path)
    {
        try { return File.GetAttributes(path); } catch { return null; }
    }

    private static bool IsCloudStub(FileAttributes a) =>
        OperatingSystem.IsWindows() && (a & (FileAttributes.Offline | (FileAttributes)0x400000 | (FileAttributes)0x40000)) != 0;

    private static bool SetTimes(string path, DateTime accessUtc, DateTime writeUtc)
    {
        try
        {
            File.SetLastWriteTimeUtc(path, writeUtc);
            File.SetLastAccessTimeUtc(path, accessUtc);
            return true;
        }
        catch { return false; }
    }

    private static bool SameContent(string a, string b)
    {
        try
        {
            using var fa = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
            using var fb = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
            var x = new byte[1 << 20];
            var y = new byte[1 << 20];
            while (true)
            {
                var n = Fill(fa, x);
                var m = Fill(fb, y);
                if (n != m || !x.AsSpan(0, n).SequenceEqual(y.AsSpan(0, m))) return false;
                if (n == 0) return true;
            }
        }
        catch { return false; }
    }

    private static int Fill(Stream s, byte[] buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var n = s.Read(buffer, total, buffer.Length - total);
            if (n == 0) break;
            total += n;
        }
        return total;
    }

    private sealed record PlanItem(string Src, string Dst, long Size);

    /// <summary>What the source says about a path. Unknown is every answer that is not "it is there" or "no such file": the drive
    /// went away, an input/output error, no permission. It is never taken for Missing.</summary>
    internal enum Presence { There, Missing, Unknown }

    internal Presence Ask(string path, out string why)
    {
        why = "";
        if (ProbeSource != null) return ProbeSource(path);
        try
        {
            File.GetAttributes(path);
            return Presence.There;
        }
        catch (FileNotFoundException) { return Presence.Missing; }
        catch (DirectoryNotFoundException) { return Presence.Missing; }   // a parent that is not there
        catch (IOException ex) when (!OperatingSystem.IsWindows() && ex.HResult == 20) { return Presence.Missing; }   // ENOTDIR: a file where a folder would be
        catch (Exception ex)
        {
            why = ex.Message;
            return Presence.Unknown;
        }
    }

    /// <summary>Source folders the plan could not read: nothing under them is known to be missing.</summary>
    private readonly HashSet<string> _unread = new(StringComparer.Ordinal);
    private bool _rootEmpty;
    private string _rootMount = "";

    /// <summary>The source folder is still the one the pass read: there, a folder that can be listed, on the same volume (a drive
    /// that went away leaves nothing at its path, or an empty folder of another volume), and not emptied since.</summary>
    private bool SourceStillThere(string srcRoot, bool full)
    {
        try
        {
            if (Ask(srcRoot, out _) != Presence.There || !Directory.Exists(srcRoot)) return false;
            if (!full) return true;
            using var entries = Directory.EnumerateFileSystemEntries(srcRoot).GetEnumerator();
            if (!entries.MoveNext() && !_rootEmpty) return false;
            return Platform.MountPoint(srcRoot) == _rootMount;
        }
        catch { return false; }
    }

    /// <summary>Copies what is new or newer under source/relative into dest/relative: a file the target lacks, or one whose
    /// source is more than 2 s newer. A newer target is never overwritten (counted in TargetNewer). Nothing is deleted.
    /// Not recursive: the files of that folder only, plus its subfolders the target does not have yet (copied whole).</summary>
    public Stats SyncSource(string source, string dest, string relative, bool recursive)
    {
        var stats = new Stats();
        // A pass that starts inside an excluded folder (node_modules/pkg) has nothing to do, however it was asked for.
        foreach (var part in relative.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries))
            if (IsExcludedName(part)) return stats;
        var srcRoot = relative.Length > 0 ? Path.Combine(source, relative) : source;
        var dstRoot = relative.Length > 0 ? Path.Combine(dest, relative) : dest;
        var rootAttributes = Attributes(srcRoot);
        if (rootAttributes == null)
        {
            // A folder that went away between the event and now is not an error.
            if (relative.Length == 0) stats.Errors.Add(Err(srcRoot, "No such file or directory"));
            return stats;
        }
        if ((rootAttributes.Value & FileAttributes.Directory) == 0) return stats;

        // One inside the other would copy into itself without end.
        var a = Path.GetFullPath(source).TrimEnd('/', '\\') + Path.DirectorySeparatorChar;
        var b = Path.GetFullPath(dest).TrimEnd('/', '\\') + Path.DirectorySeparatorChar;
        if (a.StartsWith(b, Platform.PathComparison) || b.StartsWith(a, Platform.PathComparison))
        {
            stats.Errors.Add(Loc.F("%@ и %@ — одна папка внутри другой, копирование пропущено", Loc.Abbreviate(source), Loc.Abbreviate(dest)));
            return stats;
        }

        // ── plan ──
        var plan = new List<PlanItem>();
        long planBytes = 0;
        _unread.Clear();
        _rootEmpty = true;
        _rootMount = Mirror ? Platform.MountPoint(srcRoot) : "";
        Walk(srcRoot, dstRoot, "", 1, recursive, stats, plan, ref planBytes);
        stats.PlannedCount = plan.Count;
        stats.PlannedBytes = planBytes;
        var extras = new List<string>();
        if (Mirror && !stats.Cancelled) CollectExtras(srcRoot, dstRoot, "", 1, recursive, extras, stats);
        if (stats.Cancelled || DryRun) return stats;
        if (plan.Count == 0)
        {
            TrashExtras(extras, srcRoot, dstRoot, relative.Length == 0, stats);
            return stats;
        }

        var free = Platform.FreeBytes(dstRoot);
        if (planBytes + ReserveBytes > free)
        {
            stats.Errors.Add(Loc.F("Мало места: нужно %@, свободно %@ (%@)", Loc.FormatBytes(planBytes), Loc.FormatBytes(free), Loc.Abbreviate(dstRoot)));
            return stats;
        }

        // ── copy ──
        long done = 0;
        var noSpace = false;
        foreach (var item in plan)
        {
            if (Cancelled()) { stats.Cancelled = true; break; }
            Progress?.Invoke(item.Src, done, planBytes);
            var parent = Path.GetDirectoryName(item.Dst)!;
            try { Directory.CreateDirectory(parent); }
            catch (Exception ex)
            {
                stats.Errors.Add(Err(parent, ex.Message));
                continue;
            }
            var outcome = CopyFile(item.Src, item.Dst, done, planBytes, stats, out var written, out var message);
            done += item.Size;
            if (outcome == Outcome.Cancelled) { stats.Cancelled = true; break; }
            if (outcome != Outcome.Ok)
            {
                stats.Errors.Add(Err(item.Src, message));
                if (outcome == Outcome.NoSpace) { noSpace = true; break; }
                continue;
            }
            stats.Copied++;
            stats.BytesCopied += written;
            stats.CopiedPaths.Add(item.Src);
        }
        Progress?.Invoke("", done, planBytes);
        if (!stats.Cancelled && !noSpace) TrashExtras(extras, srcRoot, dstRoot, relative.Length == 0, stats);
        return stats;
    }

    /// <summary>Mirror: what the target has under <paramref name="dstDir"/> that the source lacks. A folder the source lacks is one
    /// entry (its files are counted, not listed). One level only when not recursive, as the watcher asks. Excluded names are never counted.</summary>
    private void CollectExtras(string srcDir, string dstDir, string rel, int level, bool recursive, List<string> extras, Stats stats)
    {
        if (_unread.Contains(srcDir)) return;   // the plan has reported it
        FileSystemInfo[] entries;
        try { entries = new DirectoryInfo(dstDir).GetFileSystemInfos(); }
        catch { return; }
        Array.Sort(entries, (x, y) => string.CompareOrdinal(x.Name, y.Name));
        foreach (var entry in entries)
        {
            if (Cancelled()) { stats.Cancelled = true; return; }
            var name = entry.Name;
            if (IsExcludedName(name)) continue;
            FileAttributes attributes;
            try { attributes = entry.Attributes; } catch { continue; }
            var isFolder = (attributes & FileAttributes.Directory) != 0 && (attributes & FileAttributes.ReparsePoint) == 0;
            var entryRel = rel.Length > 0 ? rel + "/" + name : name;
            var presence = Ask(Path.Combine(srcDir, name), out var why);
            if (presence == Presence.There)
            {
                if (isFolder && (recursive || level > 1) && Directory.Exists(Path.Combine(srcDir, name)))
                    CollectExtras(Path.Combine(srcDir, name), entry.FullName, entryRel, level + 1, recursive, extras, stats);
                continue;
            }
            if (presence == Presence.Unknown)
            {
                // The source could not be asked: whether it has this is unknown, so the copy stays.
                if (stats.Errors.Count < 200) stats.Errors.Add(Loc.F("%@ — %@: копия оставлена как есть", Loc.Abbreviate(Path.Combine(srcDir, name)), why));
                continue;
            }
            extras.Add(entryRel);
            if (stats.ExtraPaths.Count < 200) stats.ExtraPaths.Add(isFolder ? entryRel + "/" : entryRel);
            if (isFolder) CountFiles(new DirectoryInfo(entry.FullName), stats);
            else
            {
                stats.ExtraCount++;
                try { stats.ExtraBytes += ((FileInfo)entry).Length; } catch { /* a link that cannot be sized counts as 0 */ }
            }
        }
    }

    private void CountFiles(DirectoryInfo dir, Stats stats)
    {
        FileSystemInfo[] entries;
        try { entries = dir.GetFileSystemInfos(); }
        catch { return; }
        foreach (var entry in entries)
        {
            try
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (entry is DirectoryInfo sub) CountFiles(sub, stats);
                else if (!IsExcludedName(entry.Name)) { stats.ExtraCount++; stats.ExtraBytes += ((FileInfo)entry).Length; }
            }
            catch { /* what cannot be read is not counted */ }
        }
    }

    private void TrashExtras(List<string> extras, string srcRoot, string dstRoot, bool whole, Stats stats)
    {
        if (extras.Count == 0) return;
        if (!SourceStillThere(srcRoot, full: true))
        {
            stats.Errors.Add(Loc.F("%@ — папка недоступна: зеркало ничего не убрало в корзину", Loc.Abbreviate(srcRoot)));
            return;
        }
        // Most of the copy going at once, or all of it because the source is empty, is what a lost source looks like.
        var had = stats.Unchanged + stats.ReplacedCount + stats.ExtraCount;
        if (!AllowMassTrash && ((stats.ExtraCount >= 50 && stats.ExtraCount * 2 > had) || (whole && _rootEmpty)))
        {
            stats.ExtrasHeld = true;
            return;
        }
        foreach (var rel in extras)
        {
            if (Cancelled()) { stats.Cancelled = true; return; }
            var path = Path.Combine(dstRoot, rel.Replace('/', Path.DirectorySeparatorChar));
            // Asked once more, now: only what the source still answers "no such file" for goes.
            var from = Path.Combine(srcRoot, rel.Replace('/', Path.DirectorySeparatorChar));
            var presence = Ask(from, out var why);
            if (presence == Presence.Unknown) stats.Errors.Add(Loc.F("%@ — %@: копия оставлена как есть", Loc.Abbreviate(from), why));
            if (presence != Presence.Missing) continue;
            if (!SourceStillThere(srcRoot, full: false))
            {
                stats.Errors.Add(Loc.F("%@ — папка недоступна: зеркало ничего не убрало в корзину", Loc.Abbreviate(srcRoot)));
                return;
            }
            try { stats.TrashedPaths.Add(Trash.Send(path)); }
            catch (Exception ex) { stats.Errors.Add(Err(path, ex.Message)); }
        }
    }

    private void Walk(string srcDir, string dstDir, string rel, int level, bool recursive, Stats stats, List<PlanItem> plan, ref long planBytes)
    {
        FileSystemInfo[] entries;
        try { entries = new DirectoryInfo(srcDir).GetFileSystemInfos(); }
        catch (Exception ex)
        {
            stats.Errors.Add(Err(srcDir, ex.Message));
            // What is under a folder that cannot be read is unknown, not missing: the mirror leaves its copy alone.
            _unread.Add(srcDir);
            return;
        }
        if (level == 1 && entries.Length > 0) _rootEmpty = false;
        Array.Sort(entries, (x, y) => string.CompareOrdinal(x.Name, y.Name));
        foreach (var entry in entries)
        {
            if (stats.Cancelled) return;
            if ((stats.Scanned & 1023) == 0 && Cancelled()) { stats.Cancelled = true; return; }
            var name = entry.Name;
            FileAttributes attributes;
            try { attributes = entry.Attributes; }
            catch (Exception ex) { stats.Errors.Add(Err(entry.FullName, ex.Message)); continue; }
            // Links and reparse points: the drive keeps none, and following them could leave the folder.
            if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
            var entryRel = rel.Length > 0 ? rel + Path.DirectorySeparatorChar + name : name;
            var target = Path.Combine(dstDir, name);
            if ((attributes & FileAttributes.Directory) != 0)
            {
                if (IsExcludedName(name)) continue;
                // The drive has this folder: an event of its own covers its changes. New folders are copied whole.
                if (!recursive && level == 1 && Attributes(target) != null) continue;
                Walk(entry.FullName, target, entryRel, level + 1, recursive, stats, plan, ref planBytes);
                continue;
            }
            if (IsExcludedName(name)) continue;
            stats.Scanned++;
            if (IsCloudStub(attributes)) { stats.SkippedCloud++; continue; }
            var src = (FileInfo)entry;
            long size, srcTime;
            DateTime srcWrite, srcAccess;
            try { size = src.Length; srcWrite = src.LastWriteTimeUtc; srcAccess = src.LastAccessTimeUtc; srcTime = Seconds(srcWrite); }
            catch (Exception ex) { stats.Errors.Add(Err(src.FullName, ex.Message)); continue; }
            var targetAttributes = Attributes(target);
            var targetExists = targetAttributes != null;
            var targetNewer = false;
            long targetSize = 0;
            if (targetExists)
            {
                if ((targetAttributes!.Value & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                {
                    stats.Errors.Add($"{Loc.Abbreviate(target)} — {Loc.L("на месте файла папка или ссылка")}");
                    continue;
                }
                var dst = new FileInfo(target);
                var dstSize = dst.Length;
                var dstWrite = dst.LastWriteTimeUtc;
                var delta = Comparable(srcTime) - Comparable(Seconds(dstWrite));
                if (delta is <= 2 and >= -2 && (dstSize == size || !SourceWinsTies)) { stats.Unchanged++; continue; }
                if (dstSize == size && SameContent(src.FullName, target))
                {
                    // Same bytes, only the times differ (a copy that lost its time): not newer either way. The
                    // target takes the source's time, so the next check finds them equal.
                    stats.Unchanged++;
                    if (!DryRun && FixTargetTimes && SetTimes(target, srcAccess, srcWrite)) stats.TimesFixed++;
                    if (!DryRun && FixSourceTimes && SetTimes(src.FullName, dst.LastAccessTimeUtc, dstWrite)) stats.TimesFixed++;
                    continue;
                }
                targetNewer = delta < -2;
                targetSize = dstSize;
                // A mirror's source wins: the target's newer version is replaced (and kept in the trash).
                if (targetNewer && !Mirror) { stats.TargetNewer++; continue; }
            }
            if (targetExists) stats.ReplacedCount++;
            plan.Add(new PlanItem(src.FullName, target, size));
            planBytes += size;
            if (stats.PlannedPaths.Count < 200)
            {
                stats.PlannedPaths.Add(entryRel);
                stats.PlannedItems.Add(new DriveItem(entryRel, size, targetExists, targetNewer, targetSize));
            }
        }
    }

    private enum Outcome { Ok, Cancelled, NoSpace, Error }

    private static bool IsDiskFull(IOException ex)
    {
        var code = ex.HResult & 0xFFFF;
        return OperatingSystem.IsWindows() ? code is 0x70 or 0x27 : ex.HResult == 28;
    }

    /// <summary>Copies into a temporary file next to the target, gives it the source's times and renames it over the
    /// target, so an interrupted copy never leaves a half file under the real name.</summary>
    private Outcome CopyFile(string src, string dst, long done, long total, Stats stats, out long written, out string message)
    {
        written = 0;
        message = "";
        var tmp = Path.Combine(Path.GetDirectoryName(dst)!, ".dsync-tmp-" + Guid.NewGuid().ToString("N")[..8]);
        var result = Outcome.Ok;
        long copied = 0;
        DateTime srcAccess, srcWrite;
        try
        {
            using var input = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
            var info = new FileInfo(src);
            srcAccess = info.LastAccessTimeUtc;
            srcWrite = info.LastWriteTimeUtc;
            using var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1);
            var buffer = new byte[Chunk];
            while (true)
            {
                if (Cancelled()) { result = Outcome.Cancelled; break; }
                var n = input.Read(buffer, 0, buffer.Length);
                if (n == 0) break;
                output.Write(buffer, 0, n);
                copied += n;
                if (Progress != null && copied >= Chunk) Progress(src, done + copied, total);
            }
            // All the data on the drive before the times are set: a write the driver flushes later moves the time to
            // now (seen on exFAT), and the copy would look newer than the source.
            if (result == Outcome.Ok) output.Flush(true);
        }
        catch (Exception ex)
        {
            TryDelete(tmp);
            message = ex.Message;
            return ex is IOException io && IsDiskFull(io) ? Outcome.NoSpace : Outcome.Error;
        }
        if (result != Outcome.Ok) { TryDelete(tmp); return result; }
        try
        {
            SetTimes(tmp, srcAccess, srcWrite);
            if (TrashReplaced && Attributes(dst) != null) stats.TrashedPaths.Add(Trash.Send(dst));
            File.Move(tmp, dst, overwrite: true);
            // Check the time it ended up with, and set it once more if it moved.
            var want = Comparable(Seconds(srcWrite));
            if (Math.Abs(Comparable(Seconds(File.GetLastWriteTimeUtc(dst))) - want) > 2)
            {
                var ok = SetTimes(dst, srcAccess, srcWrite) && Math.Abs(Comparable(Seconds(File.GetLastWriteTimeUtc(dst))) - want) <= 2;
                if (!ok) stats.Errors.Add(Loc.F("%@ — дата изменения не сохранилась", Loc.Abbreviate(dst)));
            }
        }
        catch (Exception ex)
        {
            TryDelete(tmp);
            message = ex.Message;
            return ex is IOException io && IsDiskFull(io) ? Outcome.NoSpace : Outcome.Error;
        }
        written = copied;
        return Outcome.Ok;
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { /* the engine's own temporary file; nothing else is ever deleted */ }
    }
}
