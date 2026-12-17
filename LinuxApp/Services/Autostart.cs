using System.Diagnostics;
using DriveSync.Core;

namespace DriveSync.Linux.Services;

/// <summary>"Launch at login" on Linux: a drivesync.desktop in ~/.config/autostart (XDG autostart). Created and deleted, nothing else touched.</summary>
public static class Autostart
{
    public static string FilePath
    {
        get
        {
            var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            var config = !string.IsNullOrEmpty(xdg) ? xdg : Path.Combine(Platform.HomeFolder, ".config");
            return Path.Combine(config, "autostart", "drivesync.desktop");
        }
    }

    public static bool IsEnabled => File.Exists(FilePath);

    /// <summary>The AppImage itself when run from one, else the running executable.</summary>
    private static string Executable
    {
        get
        {
            var image = Environment.GetEnvironmentVariable("APPIMAGE");
            return !string.IsNullOrEmpty(image) ? image : Environment.ProcessPath ?? "DriveSync";
        }
    }

    public static void Set(bool on)
    {
        try
        {
            if (!on)
            {
                File.Delete(FilePath);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, Content(Executable));
        }
        catch (Exception e) { Trace.TraceWarning($"autostart: {e.Message}"); }
    }

    public static string Content(string exec) =>
        "[Desktop Entry]\nType=Application\nName=DriveSync\nComment=Keeps chosen folders copied onto an external drive\n" +
        $"Exec=\"{exec}\" --hidden\nIcon=drivesync\nTerminal=false\nX-GNOME-Autostart-enabled=true\n";
}
