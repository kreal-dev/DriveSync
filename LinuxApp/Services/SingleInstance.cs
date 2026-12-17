using System.Net.Sockets;
using DriveSync.Core;

namespace DriveSync.Linux.Services;

/// <summary>One copy of the app: the first holds an exclusive lock on instance.lock and listens on a Unix socket; a later copy asks it
/// to show its window over that socket and exits.</summary>
public sealed class SingleInstance : IDisposable
{
    private readonly FileStream? _lock;
    private readonly string _socketPath;
    private Socket? _listener;
    private bool _stopped;

    public bool IsFirst { get; }

    public SingleInstance()
    {
        var dir = Path.GetDirectoryName(Settings.FilePath) ?? ".";
        Directory.CreateDirectory(dir);
        _socketPath = Path.Combine(dir, "instance.sock");
        try
        {
            _lock = new FileStream(Path.Combine(dir, "instance.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            IsFirst = true;
        }
        catch (IOException) { IsFirst = false; }
    }

    /// <summary>The first copy: call <paramref name="onShow"/> (on a worker thread) whenever another copy is started.</summary>
    public void Listen(Action onShow)
    {
        if (!IsFirst || OperatingSystem.IsWindows()) return;
        try
        {
            File.Delete(_socketPath);
            _listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            _listener.Bind(new UnixDomainSocketEndPoint(_socketPath));
            _listener.Listen(4);
        }
        catch { _listener = null; return; }
        _ = Task.Run(() =>
        {
            while (!_stopped)
            {
                try
                {
                    using var client = _listener!.Accept();
                    onShow();
                }
                catch { if (_stopped) return; }
            }
        });
    }

    /// <summary>A later copy: tell the first one to show itself.</summary>
    public void AskFirstToShow()
    {
        try
        {
            using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            socket.Connect(new UnixDomainSocketEndPoint(_socketPath));
        }
        catch { /* the first copy is starting up or has no socket: nothing more to do */ }
    }

    public void Dispose()
    {
        _stopped = true;
        try { _listener?.Dispose(); File.Delete(_socketPath); } catch { }
        _lock?.Dispose();
    }
}
