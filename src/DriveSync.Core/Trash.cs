using System.Globalization;
using System.Text;

namespace DriveSync.Core;

/// <summary>Moves a file or folder to the Recycle Bin (Windows) or the freedesktop Trash (elsewhere). Never deletes it for good.</summary>
public static class Trash
{
    /// <summary>The freedesktop Trash folder: $XDG_DATA_HOME/Trash or ~/.local/share/Trash.</summary>
    public static string FreedesktopFolder()
    {
        var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        var data = !string.IsNullOrEmpty(xdg) ? xdg : Path.Combine(Platform.HomeFolder, ".local", "share");
        return Path.Combine(data, "Trash");
    }

    /// <summary>Sends the file to the trash; returns where it went (on Windows the Recycle Bin keeps no path we can see: the original path).</summary>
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
        var trash = FreedesktopFolder();
        var files = Path.Combine(trash, "files");
        var info = Path.Combine(trash, "info");
        Directory.CreateDirectory(files);
        Directory.CreateDirectory(info);
        var baseName = Path.GetFileName(path);
        var name = baseName;
        for (var n = 2; File.Exists(Path.Combine(files, name)) || Directory.Exists(Path.Combine(files, name)) || File.Exists(Path.Combine(info, name + ".trashinfo")); n++)
            name = $"{Path.GetFileNameWithoutExtension(baseName)} {n}{Path.GetExtension(baseName)}";
        var target = Path.Combine(files, name);
        var record = "[Trash Info]\nPath=" + Encode(Path.GetFullPath(path)) + "\nDeletionDate=" +
                     DateTime.Now.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) + "\n";
        var infoPath = Path.Combine(info, name + ".trashinfo");
        File.WriteAllText(infoPath, record);
        try { if (isFolder || linkToFolder) Directory.Move(path, target); else File.Move(path, target); }
        catch { File.Delete(infoPath); throw; }
        return target;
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
