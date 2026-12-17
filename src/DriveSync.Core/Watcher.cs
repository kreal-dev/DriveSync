namespace DriveSync.Core;

/// <summary>FileSystemWatcher over the given folders. onChange gets a changed folder and whether to rescan it whole.
/// A file event reports its folder (not recursive); an error or buffer overflow reports the watched root, recursive.</summary>
public sealed class Watcher : IDisposable
{
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly SynchronizationContext? _context;
    private volatile Action<string, bool>? _onChange;

    public Watcher(IEnumerable<string> paths, Action<string, bool> onChange, SynchronizationContext? context = null)
    {
        _onChange = onChange;
        _context = context;
        foreach (var path in paths)
        {
            try
            {
                var w = new FileSystemWatcher(path)
                {
                    IncludeSubdirectories = true,
                    InternalBufferSize = 64 * 1024,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
                };
                var root = path;
                w.Created += (_, e) => Report(Parent(e.FullPath), false);
                w.Changed += (_, e) => Report(Parent(e.FullPath), false);
                w.Deleted += (_, e) => Report(Parent(e.FullPath), false);
                w.Renamed += (_, e) => { Report(Parent(e.OldFullPath), false); Report(Parent(e.FullPath), false); };
                w.Error += (_, _) => Report(root, true);
                w.EnableRaisingEvents = true;
                _watchers.Add(w);
            }
            catch { /* a folder that cannot be watched is still copied by the full passes */ }
        }
    }

    private static string Parent(string path) => Path.GetDirectoryName(path) ?? path;

    private void Report(string path, bool recursive)
    {
        var callback = _onChange;
        if (callback == null) return;
        if (_context != null) _context.Post(_ => _onChange?.Invoke(path, recursive), null);
        else callback(path, recursive);
    }

    public void Stop()
    {
        _onChange = null;
        foreach (var w in _watchers)
        {
            try { w.EnableRaisingEvents = false; w.Dispose(); } catch { /* already gone */ }
        }
        _watchers.Clear();
    }

    public void Dispose() => Stop();
}
