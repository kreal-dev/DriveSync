namespace DriveSync.Core;

/// <summary>What a drive offers: its name, free and total bytes.</summary>
public readonly record struct VolumeDetails(string Name, long Free, long Total);

/// <summary>The few things that differ between Windows, macOS and Linux. Nothing here asks for a permission or changes a system setting.</summary>
public static class Platform
{
    public static string HomeFolder => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static StringComparison PathComparison => OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    private static readonly string[] WindowsNever =
        ["AppData", "Favorites", "Links", "Searches", "Contacts", "3D Objects", "Saved Games"];
    private static readonly string[] MacNever = ["Library", "Applications", "Public"];

    /// <summary>A subfolder of the profile that is not offered: system or app data, hidden, or a link.</summary>
    public static bool IsNeverOffered(DirectoryInfo dir)
    {
        var name = dir.Name;
        FileAttributes attributes;
        try { attributes = dir.Attributes; } catch { return true; }
        if ((attributes & FileAttributes.ReparsePoint) != 0) return true;
        if (name.StartsWith('.')) return true;
        if (OperatingSystem.IsWindows())
        {
            if ((attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) return true;
            return WindowsNever.Contains(name, StringComparer.OrdinalIgnoreCase) || name.StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase);
        }
        if (name.StartsWith('.') || (attributes & FileAttributes.Hidden) != 0) return true;
        if (OperatingSystem.IsMacOS()) return MacNever.Contains(name, StringComparer.Ordinal) || name.EndsWith(".app", StringComparison.Ordinal);
        return name == "snap";
    }

    /// <summary>The drive holding <paramref name="path"/> (or its nearest existing parent): name, free and total bytes. Null when unknown.</summary>
    public static VolumeDetails? VolumeInfo(string root)
    {
        try
        {
            var full = Path.GetFullPath(root);
            while (!Directory.Exists(full) && Path.GetDirectoryName(full) is { Length: > 0 } parent) full = parent;
            DriveInfo? best = null;
            var bestLength = -1;
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    var mount = drive.RootDirectory.FullName;
                    if (!full.StartsWith(mount, PathComparison) || mount.Length <= bestLength) continue;
                    if (!drive.IsReady) continue;
                    best = drive;
                    bestLength = mount.Length;
                }
                catch { /* a mount that cannot be read is not the one */ }
            }
            if (best == null) return null;
            string name = "";
            // Windows has volume labels; on Linux and macOS .NET gives the mount path there, so the mount point's own
            // name stands for the drive (/media/me/Backup → Backup).
            if (OperatingSystem.IsWindows()) { try { name = best.VolumeLabel; } catch { name = ""; } }
            else name = Path.GetFileName(best.RootDirectory.FullName.TrimEnd('/'));
            if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileName(root.TrimEnd('/', '\\'));
            if (string.IsNullOrWhiteSpace(name)) name = best.Name;
            return new VolumeDetails(name, best.AvailableFreeSpace, best.TotalSize);
        }
        catch { return null; }
    }

    /// <summary>The name of the volume holding <paramref name="path"/> (the nearest existing parent is used when it is not there yet):
    /// Windows "C:", macOS the name Finder shows (/Volumes/9100PRO → "9100PRO", the system volume → "Macintosh HD"),
    /// Linux the mount point's name ("/" → the machine's name). Never empty.</summary>
    public static string VolumeName(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            while (!Directory.Exists(full) && !File.Exists(full) && Path.GetDirectoryName(full) is { Length: > 0 } parent) full = parent;
            if (OperatingSystem.IsWindows())
            {
                // "Drive D", as Windows people say it, not "D:" (which reads badly before a colon of the text's own).
                var root = (Path.GetPathRoot(full) ?? "").TrimEnd('/', '\\', ':');
                if (root.Length == 1) return Loc.F("Диск %@", root.ToUpperInvariant());
                if (root.Length > 0) return root;
            }
            else
            {
                full = Canonical(full);
                var mount = "/";
                foreach (var drive in DriveInfo.GetDrives())
                {
                    try
                    {
                        var m = drive.RootDirectory.FullName.TrimEnd('/');
                        if (m.Length > mount.TrimEnd('/').Length && (full == m || full.StartsWith(m + "/", StringComparison.Ordinal))) mount = m;
                    }
                    catch { /* a mount that cannot be read is not the one */ }
                }
                if (mount != "/" && !mount.StartsWith("/System/Volumes/", StringComparison.Ordinal))
                {
                    var name = System.IO.Path.GetFileName(mount);
                    if (name.Length > 0) return name;
                }
                if (OperatingSystem.IsMacOS()) return MacSystemVolumeName();
                return Environment.MachineName;
            }
        }
        catch { /* falls back below */ }
        var last = System.IO.Path.GetFileName(path.TrimEnd('/', '\\'));
        return last.Length > 0 ? last : (OperatingSystem.IsWindows() ? "C:" : Environment.MachineName);
    }

    /// <summary>The system volume's name on macOS: /Volumes/&lt;name&gt; is a link to "/".</summary>
    private static string MacSystemVolumeName()
    {
        try
        {
            foreach (var d in new DirectoryInfo("/Volumes").EnumerateDirectories())
                if (d.LinkTarget == "/") return d.Name;
        }
        catch { /* no /Volumes */ }
        return "Macintosh HD";
    }

    /// <summary>The full path with every link on the way resolved (/var → /private/var), so two spellings of one place compare equal.
    /// The part of the path that does not exist is kept as written.</summary>
    public static string Canonical(string path, int depth = 0)
    {
        string full;
        try { full = Path.GetFullPath(path); } catch { return path; }
        if (depth > 8) return full;
        var root = Path.GetPathRoot(full) ?? "";
        var current = root;
        foreach (var part in full[root.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            var next = Path.Combine(current, part);
            try
            {
                FileSystemInfo info = Directory.Exists(next) ? new DirectoryInfo(next) : new FileInfo(next);
                if (info.Exists || info.LinkTarget != null)
                    if (info.ResolveLinkTarget(true) is { } target) next = Canonical(target.FullName, depth + 1);
            }
            catch { /* what cannot be read stays as written */ }
            current = next;
        }
        return current.Length > root.Length ? current.TrimEnd(Path.DirectorySeparatorChar) : current;
    }

    /// <summary>The root of the volume holding <paramref name="path"/> (the nearest existing parent is used when it is not there):
    /// "E:\\" on Windows, the mount point elsewhere ("/" when no other mount holds it). Links on the way are resolved.</summary>
    public static string MountPoint(string path)
    {
        var full = Path.GetFullPath(path);
        if (OperatingSystem.IsWindows()) return Path.GetPathRoot(full) ?? "";
        while (!Directory.Exists(full) && !File.Exists(full) && Path.GetDirectoryName(full) is { Length: > 0 } parent) full = parent;
        full = Canonical(full);
        var mount = "/";
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                var m = drive.RootDirectory.FullName.TrimEnd('/');
                if (m.Length > mount.Length && (full == m || full.StartsWith(m + "/", StringComparison.Ordinal))) mount = m;
            }
            catch { /* a mount that cannot be read is not the one */ }
        }
        return mount;
    }

    /// <summary>Free bytes on the volume holding <paramref name="path"/>; long.MaxValue when it cannot be told.</summary>
    public static long FreeBytes(string path) => VolumeInfo(path)?.Free ?? long.MaxValue;
}
