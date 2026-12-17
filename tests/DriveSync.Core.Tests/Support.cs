using System.Globalization;
using DriveSync.Core;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace DriveSync.Core.Tests;

/// <summary>Everything a test touches lives in one temporary folder; settings path, language, home and trash are pinned to it.</summary>
public sealed class World : IDisposable
{
    public string Root { get; }
    public string Src { get; }
    public string Dst { get; }
    public Engine Engine { get; }
    private readonly Dictionary<string, string?> _env = [];
    private readonly CultureInfo _culture = CultureInfo.CurrentUICulture;

    public World(bool populate = true)
    {
        Root = Path.Combine(Path.GetTempPath(), "drivesync-test-" + Guid.NewGuid().ToString("N")[..10]);
        Src = Path.Combine(Root, "Mac", "Downloads");
        Dst = Path.Combine(Root, "Drive", "Downloads");
        Directory.CreateDirectory(Root);
        Pin("DRIVESYNC_SETTINGS", Path.Combine(Root, "settings.json"));
        Pin("DRIVESYNC_LANG", "en");
        Pin("DRIVESYNC_HOME", Path.Combine(Root, "home"));
        Pin("XDG_DATA_HOME", Path.Combine(Root, "xdg-data"));
        Pin("XDG_CONFIG_HOME", Path.Combine(Root, "xdg-config"));
        Engine = new Engine { Excluded = ["node_modules", "*.nosync"], ReserveBytes = 0 };
        if (populate) Populate();
    }

    public void Pin(string name, string? value)
    {
        if (!_env.ContainsKey(name)) _env[name] = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, value);
    }

    /// <summary>The source of the original self-test: 3 real files and everything that must be left out.</summary>
    public void Populate()
    {
        Put(Src, "a.txt", "one");
        Put(Src, "sub/b.txt", "bee");
        Put(Src, "Фото альбом/ё.txt", "юникод");
        Put(Src, ".DS_Store", "x");
        Put(Src, "._a.txt", "x");
        Put(Src, "node_modules/pkg/index.js", "x");
        Put(Src, "app.nosync/big.bin", "x");
        try { File.CreateSymbolicLink(Path.Combine(Src, "link"), Path.GetTempPath()); } catch { /* no right to make links here */ }
        Put(Dst, "only-on-drive.txt", "keep me");
    }

    public static void Put(string root, string rel, string text)
    {
        var path = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    public static string Get(string root, string rel) => File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
    public static bool Has(string root, string rel) => File.Exists(Path.Combine(root, rel)) || Directory.Exists(Path.Combine(root, rel)) ||
                                                      File.Exists(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
    public static void SetMTime(string root, string rel, long unix) =>
        File.SetLastWriteTimeUtc(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), DateTime.UnixEpoch.AddSeconds(unix));
    public static long MTime(string root, string rel) =>
        new DateTimeOffset(File.GetLastWriteTimeUtc(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)))).ToUnixTimeSeconds();

    public Stats Push(bool recursive = true, string relative = "") => Engine.SyncSource(Src, Dst, relative, recursive);

    /// <summary>The drive to Mac engine: the Mac wins ties.</summary>
    public Engine Back(bool dry) => new() { ReserveBytes = 0, SourceWinsTies = false, DryRun = dry };

    public void Dispose()
    {
        foreach (var (name, value) in _env) Environment.SetEnvironmentVariable(name, value);
        CultureInfo.CurrentUICulture = _culture;
        try { Directory.Delete(Root, true); } catch { /* the temporary folder is the test's own */ }
    }
}
