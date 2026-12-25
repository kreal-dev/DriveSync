using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace DriveSync.Core;

/// <summary>Moves a file or folder to a trash on the volume it is on, so nothing is copied between drives and nothing is ever
/// deleted for good. Windows: the Recycle Bin where it is sure to keep the item, else the folder ".DriveSync-Trash" at the
/// volume's root. Elsewhere the freedesktop Trash: the home one for the home volume, "$topdir/.Trash-$uid" for another.</summary>
public static class Trash
{
    /// <summary>The app's own trash folder at a volume's root, used where the Recycle Bin would delete for good.</summary>
    public const string OwnFolderName = ".DriveSync-Trash";

    /// <summary>The freedesktop home Trash folder: $XDG_DATA_HOME/Trash or ~/.local/share/Trash.</summary>
    public static string FreedesktopFolder()
    {
        var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        var data = !string.IsNullOrEmpty(xdg) ? xdg : Path.Combine(Platform.HomeFolder, ".local", "share");
        return Path.Combine(data, "Trash");
    }

    /// <summary>Sends the file to the trash; returns where it went (the Recycle Bin keeps no path we can see: the original path).
    /// Throws, leaving the item where it is, when no trash on its volume can take it.</summary>
    public static string Send(string path)
    {
        var isFolder = Directory.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;
        // A link to a folder is moved as a folder entry (the link itself, never what it points to).
        var linkToFolder = !isFolder && Directory.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        if (OperatingSystem.IsWindows())
        {
            // A junction or folder link holds no data of its own, and the Recycle Bin could follow it into its target:
            // only the link is removed.
            if (linkToFolder)
            {
                Directory.Delete(path, recursive: false);
                return path;
            }
            // The shell deletes for good, without a word, what the Recycle Bin cannot take (FOF_ALLOWUNDO is "if possible"):
            // a removable or network drive has no bin, the bin can be switched off, and an item can be larger than the bin.
            if (!RecycleBinKeeps(path, isFolder)) return SendToFolder(path, Path.Combine(Platform.MountPoint(path), OwnFolderName));
            if (isFolder)
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                return path;
            }
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            return path;
        }
        // The home trash only for what is on its volume: from another one the move would be a copy of everything onto the
        // home disk (and fails outright for a folder).
        var top = Platform.MountPoint(Path.GetDirectoryName(Path.GetFullPath(path)) ?? path);
        if (top == Platform.MountPoint(FreedesktopFolder())) return SendToTrashFolder(path, FreedesktopFolder(), null, isFolder || linkToFolder);
        return SendToVolumeTrash(path, top, UserId());
    }

    [DllImport("libc")]
    private static extern uint getuid();

    /// <summary>The user's numeric id, as the volume trash is named after it.</summary>
    private static int UserId()
    {
        try
        {
            // "Uid:	1000	1000	1000	1000": the real id first.
            foreach (var line in File.ReadLines("/proc/self/status"))
                if (line.StartsWith("Uid:", StringComparison.Ordinal))
                    return int.Parse(line[4..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[0], CultureInfo.InvariantCulture);
        }
        catch { /* no /proc (macOS): ask the C library */ }
        return (int)getuid();
    }

    /// <summary>The freedesktop trash of another volume: "$topdir/.Trash/$uid" when an administrator set ".Trash" up (a real folder
    /// with the sticky bit), else "$topdir/.Trash-$uid", made when needed. Its records give the path relative to the volume's root.</summary>
    internal static string SendToVolumeTrash(string path, string topDir, int uid)
    {
        var id = uid.ToString(CultureInfo.InvariantCulture);
        var isFolder = Directory.Exists(path);
        var shared = Path.Combine(topDir, ".Trash");
        var folder = Path.Combine(topDir, ".Trash-" + id);
        try
        {
            var info = new DirectoryInfo(shared);
            if (info.Exists && info.LinkTarget == null && !OperatingSystem.IsWindows() && (File.GetUnixFileMode(shared) & UnixFileMode.StickyBit) != 0)
                folder = Path.Combine(shared, id);
        }
        catch { /* a ".Trash" that cannot be checked is not used */ }
        return SendToTrashFolder(path, folder, topDir, isFolder);
    }

    /// <summary>Moves into a freedesktop trash folder (files/ and info/). <paramref name="topDir"/>: the volume's root for a
    /// volume trash, whose records hold relative paths; null for the home trash (absolute paths).</summary>
    private static string SendToTrashFolder(string path, string trash, string? topDir, bool asFolder)
    {
        var files = Path.Combine(trash, "files");
        var info = Path.Combine(trash, "info");
        if (!OperatingSystem.IsWindows() && !Directory.Exists(trash))
            Directory.CreateDirectory(trash, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Directory.CreateDirectory(files);
        Directory.CreateDirectory(info);
        var full = Path.GetFullPath(path);
        var name = FreeName(Path.GetFileName(full), n => File.Exists(Path.Combine(files, n)) || Directory.Exists(Path.Combine(files, n)) ||
                                                         File.Exists(Path.Combine(info, n + ".trashinfo")));
        var target = Path.Combine(files, name);
        var recorded = full;
        if (topDir != null)
        {
            // Relative to the volume's root, as the path is written (the root may be reached through a link).
            var canonical = Path.Combine(Platform.Canonical(Path.GetDirectoryName(full) ?? full), Path.GetFileName(full));
            recorded = Path.GetRelativePath(Platform.Canonical(topDir), canonical).Replace(Path.DirectorySeparatorChar, '/');   // the format's separator is "/" everywhere
        }
        var record = "[Trash Info]\nPath=" + Encode(recorded) + "\nDeletionDate=" +
                     DateTime.Now.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) + "\n";
        var infoPath = Path.Combine(info, name + ".trashinfo");
        File.WriteAllText(infoPath, record);
        try { if (asFolder) Directory.Move(path, target); else File.Move(path, target); }
        catch { File.Delete(infoPath); throw; }
        return target;
    }

    /// <summary>Moves into a plain folder on the same volume, under a name that is free there ("name 2.ext").</summary>
    internal static string SendToFolder(string path, string folder)
    {
        var isFolder = Directory.Exists(path);
        Directory.CreateDirectory(folder);
        var name = FreeName(Path.GetFileName(Path.GetFullPath(path)), n => File.Exists(Path.Combine(folder, n)) || Directory.Exists(Path.Combine(folder, n)));
        var target = Path.Combine(folder, name);
        if (isFolder) Directory.Move(path, target); else File.Move(path, target);
        return target;
    }

    private static string FreeName(string baseName, Func<string, bool> taken)
    {
        var name = baseName;
        for (var n = 2; taken(name); n++)
            name = $"{Path.GetFileNameWithoutExtension(baseName)} {n}{Path.GetExtension(baseName)}";
        return name;
    }

    // ───────────── Windows: is the Recycle Bin sure to keep it? ─────────────

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeNameForVolumeMountPoint(string mountPoint, StringBuilder volumeName, uint bufferLength);

    /// <summary>True only when everything says the Recycle Bin takes the item: a fixed local drive, the bin not switched off for
    /// the user or the volume, and the item no larger than the bin. Any doubt is false, and the item goes to the app's own folder.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static bool RecycleBinKeeps(string path, bool isFolder)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetPathRoot(full) ?? "";
            if (root.Length == 0 || root.StartsWith(@"\\", StringComparison.Ordinal)) return false;   // a network share has no bin
            var drive = new DriveInfo(root);
            if (drive.DriveType != DriveType.Fixed) return false;   // removable (USB sticks, cards), network, RAM, optical
            const string explorer = @"Software\Microsoft\Windows\CurrentVersion";
            foreach (var hive in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
            {
                using var policy = hive.OpenSubKey(explorer + @"\Policies\Explorer");
                if (policy?.GetValue("NoRecycleFiles") is int off && off != 0) return false;
            }
            long capacity = drive.TotalSize / 20;   // the bin's size when nothing says otherwise is no smaller than 5 % of the drive
            using (var bins = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(explorer + @"\Explorer\BitBucket"))
            {
                if (bins?.GetValue("NukeOnDelete") is int all && all != 0) return false;
                var volume = new StringBuilder(64);
                if (bins != null && GetVolumeNameForVolumeMountPoint(root, volume, (uint)volume.Capacity))
                {
                    // "\\?\Volume{guid}\" → "{guid}"
                    var text = volume.ToString();
                    int open = text.IndexOf('{'), close = text.IndexOf('}');
                    if (open >= 0 && close > open)
                    {
                        using var own = bins.OpenSubKey(@"Volume\" + text[open..(close + 1)]);
                        if (own?.GetValue("NukeOnDelete") is int nuke && nuke != 0) return false;
                        if (own?.GetValue("MaxCapacity") is int megabytes && megabytes > 0) capacity = Math.Min(capacity, megabytes * 1024L * 1024L);
                    }
                }
            }
            return Size(full, isFolder, capacity) <= capacity;
        }
        catch { return false; }
    }

    /// <summary>The bytes of a file or of everything in a folder; stops counting once past <paramref name="limit"/>.</summary>
    private static long Size(string path, bool isFolder, long limit)
    {
        if (!isFolder) return new FileInfo(path).Length;
        long total = 0;
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
        foreach (var file in new DirectoryInfo(path).EnumerateFiles("*", options))
        {
            total += file.Length;
            if (total > limit) break;
        }
        return total;
    }

    private static string Encode(string path)
    {
        var sb = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(path))
        {
            var c = (char)b;
            if (b < 128 && (char.IsAsciiLetterOrDigit(c) || c is '/' or '-' or '_' or '.' or '~')) sb.Append(c);
            else sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }
}
