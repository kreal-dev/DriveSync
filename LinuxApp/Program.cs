using Avalonia;

namespace DriveSync.Linux;

internal static class Program
{
    /// <summary>"--capture &lt;folder&gt;": open the window, save a PNG of each page (folders.png, log.png, settings.png) and quit.</summary>
    public static string? CaptureFolder { get; private set; }

    /// <summary>"--folder-settings &lt;name&gt;" / "--compare &lt;name&gt;" (with --capture): only that picture, of the open flyout or the Compare window.</summary>
    public static string? CaptureFolderSettings { get; private set; }
    public static string? CaptureCompare { get; private set; }

    /// <summary>"--hidden" (the login item): start in the tray without showing the window.</summary>
    public static bool StartHidden { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        var capture = Array.IndexOf(args, "--capture");
        if (capture >= 0 && capture + 1 < args.Length) CaptureFolder = args[capture + 1];
        var fs = Array.IndexOf(args, "--folder-settings");
        if (fs >= 0 && fs + 1 < args.Length) CaptureFolderSettings = args[fs + 1];
        var cmp = Array.IndexOf(args, "--compare");
        if (cmp >= 0 && cmp + 1 < args.Length) CaptureCompare = args[cmp + 1];
        StartHidden = args.Contains("--hidden");
        if (CaptureFolder != null && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DRIVESYNC_SETTINGS")))
        {
            // A capture runs the real app; it must never touch the user's own settings.
            Console.Error.WriteLine("--capture needs DRIVESYNC_SETTINGS pointing at a temporary settings file.");
            return 2;
        }
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return Environment.ExitCode;
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .With(new X11PlatformOptions { WmClass = "DriveSync" })
            .LogToTrace();
}
