using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace DriveSync.Core;

public sealed class Settings
{
    /// <summary>The drive's folder the selected folders go into; empty until chosen. Never created by the app.</summary>
    public string DestinationRoot { get; set; } = "";
    public bool AutoSync { get; set; } = true;
    /// <summary>Set up and started: until the first "Start Syncing", nothing is copied by itself (first launch).</summary>
    public bool Ready { get; set; }
    public string Theme { get; set; } = "dark";
    /// <summary>File and folder names never copied; "*.nosync" matches by suffix.</summary>
    public List<string> Excluded { get; set; } = ["node_modules", ".venv", "DerivedData", "*.nosync"];
    public List<Folder> Folders { get; } = [];
    /// <summary>The folder whose subfolders are offered; empty: the home folder.</summary>
    public string SourceRoot { get; set; } = "";
    /// <summary>Drive roots used before, newest first, at most 8, so another drive can be picked while it is unplugged.</summary>
    public List<string> KnownDrives { get; set; } = [];

    /// <summary>DRIVESYNC_SETTINGS; else %APPDATA%\DriveSync\settings.json on Windows, $XDG_CONFIG_HOME or ~/.config elsewhere.</summary>
    public static string FilePath
    {
        get
        {
            var env = Environment.GetEnvironmentVariable("DRIVESYNC_SETTINGS");
            if (!string.IsNullOrEmpty(env)) return env;
            if (OperatingSystem.IsWindows())
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DriveSync", "settings.json");
            var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            var config = !string.IsNullOrEmpty(xdg) ? xdg : Path.Combine(Platform.HomeFolder, ".config");
            return Path.Combine(config, "DriveSync", "settings.json");
        }
    }

    public static Settings Load() => LoadFrom(FilePath);

    public static Settings LoadFrom(string path)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(File.ReadAllBytes(path)); } catch { return new Settings(); }
        using (doc) return FromJson(doc.RootElement);
    }

    private static Settings FromJson(JsonElement root)
    {
        var s = new Settings();
        {
            if (root.ValueKind != JsonValueKind.Object) return s;
            if (Str(root, "sourceRoot") is { } sr) s.SourceRoot = sr.Length > 0 ? Local(sr) : "";
            if (root.TryGetProperty("knownDrives", out var kd) && kd.ValueKind == JsonValueKind.Array)
                s.KnownDrives = kd.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).Take(8).ToList();
            if (Str(root, "destinationRoot") is { } dest) s.DestinationRoot = dest;
            if (Bool(root, "autoSync") is { } auto) s.AutoSync = auto;
            if (Str(root, "theme") is { } theme) s.Theme = theme;
            if (root.TryGetProperty("excluded", out var ex) && ex.ValueKind == JsonValueKind.Array)
                s.Excluded = ex.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToList();
            if (root.TryGetProperty("folders", out var folders) && folders.ValueKind == JsonValueKind.Array)
                foreach (var d in folders.EnumerateArray())
                {
                    if (d.ValueKind != JsonValueKind.Object || Str(d, "path") is not { } p) continue;
                    var f = new Folder
                    {
                        Path = Local(p),
                        Destination = Str(d, "destination") ?? "",
                        Mirror = Bool(d, "mirror") ?? false,
                        MirrorFromDrive = Str(d, "mirrorFrom") == "drive",
                        Enabled = Bool(d, "enabled") ?? false,
                        Custom = Bool(d, "custom") ?? false,
                        LastCopied = Long(d, "lastCopied"),
                        LastErrors = Long(d, "lastErrors"),
                        DriveNewerCount = Long(d, "driveNewerCount"),
                        DriveNewerBytes = Long(d, "driveNewerBytes"),
                    };
                    if (d.TryGetProperty("lastSync", out var ls) && ls.ValueKind == JsonValueKind.Number)
                        f.LastSync = DateTime.UnixEpoch.AddSeconds(ls.GetDouble());
                    if (d.TryGetProperty("driveNewerItems", out var items) && items.ValueKind == JsonValueKind.Array)
                        f.DriveNewerItems = items.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object && Str(i, "path") != null)
                            .Select(i => new DriveItem(Str(i, "path")!, Long(i, "size"), Bool(i, "newer") ?? false)).ToList();
                    if (d.TryGetProperty("lastErrorList", out var errs) && errs.ValueKind == JsonValueKind.Array)
                        f.LastErrorList = errs.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToList();
                    s.Folders.Add(f);
                }
            // Settings from before the first-launch setup: a drive and a ticked folder mean it was already started.
            s.Ready = Bool(root, "ready") ?? (s.DestinationRoot.Length > 0 && s.Folders.Any(f => f.Enabled));
        }
        return s;
    }

    /// <summary>"~/x" ↔ "C:\\Users\\me\\x": exported settings name home paths with "~" so they fit another user's home.</summary>
    private static string Portable(string path)
    {
        var home = Platform.HomeFolder.TrimEnd('/', '\\');
        if (home.Length == 0) return path;
        if (string.Equals(path.TrimEnd('/', '\\'), home, Platform.PathComparison)) return "~";
        foreach (var sep in new[] { '/', '\\' })
            if (path.StartsWith(home + sep, Platform.PathComparison)) return "~/" + path[(home.Length + 1)..].Replace('\\', '/');
        return path;
    }

    private static string Local(string path)
    {
        if (path == "~") return Platform.HomeFolder;
        if (path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith("~\\", StringComparison.Ordinal))
            return Path.Combine(Platform.HomeFolder, path[2..].Replace('/', Path.DirectorySeparatorChar));
        return path;
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool? Bool(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => v.GetDouble() != 0,
            _ => null,
        };
    }

    private static long Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? (v.TryGetInt64(out var l) ? l : (long)v.GetDouble()) : 0;

    public void Save() => SaveTo(FilePath);

    /// <summary>The same keys, sorted, as the Mac version writes.</summary>
    public void SaveTo(string path)
    {
        try { WriteFile(path, ToJson(portable: false)); }
        catch { /* settings that cannot be written are not worth stopping a copy for */ }
    }

    /// <summary>The settings as a file to carry to another computer: home paths as "~/…", no per-pass results, "app":"DriveSync".
    /// Throws when it cannot be written.</summary>
    public void Export(string path) => WriteFile(path, ToJson(portable: true));

    /// <summary>The message of the exception thrown when a file is not a settings file (a key of the texts).</summary>
    public const string NotSettingsFile = "Это не файл настроек DriveSync";

    /// <summary>Reads an exported (or saved) settings file. A file without a "folders" array is refused with an
    /// <see cref="InvalidDataException"/> whose message is the key <see cref="NotSettingsFile"/> (show it with Loc.L). "~/" is expanded to this user's home.</summary>
    public static Settings Import(string path)
    {
        var bytes = File.ReadAllBytes(path);
        JsonDocument doc;
        try { doc = JsonDocument.Parse(bytes); } catch (JsonException) { throw new InvalidDataException(NotSettingsFile); }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("folders", out var f) || f.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException(NotSettingsFile);
            return FromJson(root);
        }
    }

    /// <summary>Takes over everything from <paramref name="other"/>, keeping this object (and its folder list) the one in use.</summary>
    public void ReplaceWith(Settings other)
    {
        DestinationRoot = other.DestinationRoot;
        AutoSync = other.AutoSync;
        Ready = other.Ready;
        Theme = other.Theme;
        Excluded = other.Excluded;
        SourceRoot = other.SourceRoot;
        KnownDrives = other.KnownDrives;
        Folders.Clear();
        Folders.AddRange(other.Folders);
    }

    private static void WriteFile(string path, byte[] bytes)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, bytes);
        File.Move(tmp, path, overwrite: true);
    }

    private byte[] ToJson(bool portable)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            if (portable) w.WriteString("app", "DriveSync");
            w.WriteBoolean("autoSync", AutoSync);
            w.WriteString("destinationRoot", DestinationRoot);
            w.WriteStartArray("excluded");
            foreach (var e in Excluded) w.WriteStringValue(e);
            w.WriteEndArray();
            w.WriteStartArray("folders");
            foreach (var f in Folders)
            {
                w.WriteStartObject();
                w.WriteBoolean("custom", f.Custom);
                if (f.Destination.Length > 0) w.WriteString("destination", f.Destination);
                if (!portable)
                {
                    w.WriteNumber("driveNewerBytes", f.DriveNewerBytes);
                    w.WriteNumber("driveNewerCount", f.DriveNewerCount);
                    w.WriteStartArray("driveNewerItems");
                    foreach (var i in f.DriveNewerItems)
                    {
                        w.WriteStartObject();
                        w.WriteBoolean("newer", i.Newer);
                        w.WriteString("path", i.Path);
                        w.WriteNumber("size", i.Size);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                }
                w.WriteBoolean("enabled", f.Enabled);
                if (!portable)
                {
                    w.WriteNumber("lastCopied", f.LastCopied);
                    w.WriteStartArray("lastErrorList");
                    foreach (var e in f.LastErrorList) w.WriteStringValue(e);
                    w.WriteEndArray();
                    w.WriteNumber("lastErrors", f.LastErrors);
                    if (f.LastSync is { } ls) w.WriteNumber("lastSync", (ls.ToUniversalTime() - DateTime.UnixEpoch).TotalSeconds);
                }
                if (f.Mirror) w.WriteBoolean("mirror", true);
                w.WriteString("mirrorFrom", f.MirrorFromDrive ? "drive" : "mac");
                w.WriteString("path", portable ? Portable(f.Path) : f.Path);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            // The new keys are written when they say something, so a file of the old kind stays one.
            if (KnownDrives.Count > 0)
            {
                w.WriteStartArray("knownDrives");
                foreach (var d in KnownDrives) w.WriteStringValue(d);
                w.WriteEndArray();
            }
            w.WriteBoolean("ready", Ready);
            if (SourceRoot.Length > 0) w.WriteString("sourceRoot", portable ? Portable(SourceRoot) : SourceRoot);
            w.WriteString("theme", Theme);
            w.WriteEndObject();
        }
        return stream.ToArray();
    }

    private static int Rank(Folder f)
    {
        if (f.Custom) return 100;
        string[] order = ["Desktop", "Documents", "Downloads", "Movies", "Music", "Pictures"];
        var i = Array.IndexOf(order, f.Name);
        if (i < 0 && f.Name == "Videos") i = 3;
        return i < 0 ? 50 : i;
    }

    /// <summary>Adds the home folders that are not in the list yet (unticked) and sorts the list.</summary>
    public void MergeHomeFolders(string home)
    {
        // Gone from the source folder and not ticked: it leaves the list (a ticked one stays and shows it is missing).
        var root = Platform.Canonical(home);
        Folders.RemoveAll(f => !f.Custom && !f.Enabled && !Directory.Exists(f.Path) &&
                               Path.GetDirectoryName(f.Path) is { } parent && Platform.Canonical(parent) == root);
        var known = Folders.Select(f => f.Path).ToHashSet();
        try
        {
            foreach (var dir in new DirectoryInfo(home).EnumerateDirectories())
            {
                if (Platform.IsNeverOffered(dir) || known.Contains(dir.FullName)) continue;
                Folders.Add(new Folder { Path = dir.FullName });
            }
        }
        catch { /* an unreadable home offers nothing */ }
        var sorted = Folders.OrderBy(Rank).ThenBy(f => f.Name, Comparer<string>.Create((a, b) =>
            string.Compare(a, b, CultureInfo.InvariantCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering))).ToList();
        Folders.Clear();
        Folders.AddRange(sorted);
    }

    /// <summary>Where a source folder lands on the drive.</summary>
    public string DestinationFor(Folder folder) => Path.Combine(DestinationRoot, folder.Destination.Length > 0 ? folder.Destination.Replace('/', Path.DirectorySeparatorChar) : folder.Name);

    /// <summary>The folder whose subfolders are offered now: the one chosen in Settings, else the home folder.</summary>
    public string EffectiveSourceRoot => SourceRoot.Length > 0 ? SourceRoot : SyncModel.HomeFolder;

    /// <summary>Offers the subfolders of a new source folder: unticked ones of the old one leave, ticked ones stay (as added by hand).
    /// Paths are compared with links resolved and made full, so two spellings of one folder are the same.</summary>
    public void ChangeSourceRoot(string root)
    {
        var old = Platform.Canonical(EffectiveSourceRoot);
        SourceRoot = string.Equals(Platform.Canonical(root), Platform.Canonical(SyncModel.HomeFolder), Platform.PathComparison) ? "" : root;
        var keep = new List<Folder>();
        foreach (var f in Folders)
        {
            var parent = Path.GetDirectoryName(f.Path.TrimEnd('/', '\\'));
            var offered = !f.Custom && !string.IsNullOrEmpty(parent) && string.Equals(Platform.Canonical(parent), old, Platform.PathComparison);
            if (offered && !f.Enabled) continue;  // an unticked suggestion of the old folder
            if (offered) f.Custom = true;          // a ticked one stays, now as added by hand
            keep.Add(f);
        }
        Folders.Clear();
        Folders.AddRange(keep);
    }

    /// <summary>Remembers a drive root (newest first, at most 8).</summary>
    public void RememberDrive(string root)
    {
        if (string.IsNullOrEmpty(root)) return;
        var list = KnownDrives.Where(d => d != root).Prepend(root).Take(8).ToList();
        KnownDrives = list;
    }

    public Folder? FolderContaining(string path)
    {
        foreach (var f in Folders)
            if (path == f.Path || path.StartsWith(f.Path + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
                path.StartsWith(f.Path + "/", StringComparison.Ordinal)) return f;
        return null;
    }

    /// <summary>The drive is there: the root exists and is a folder.</summary>
    public bool DestinationAvailable => DestinationRoot.Length > 0 && Directory.Exists(DestinationRoot);
}
