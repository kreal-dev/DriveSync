using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using DriveSync.Core;

namespace DriveSync.Linux.Services;

/// <summary>Where the window opens. First launch: 80 % of the work area of the primary screen, centred. After that the saved size,
/// position and "maximized" (window.json next to settings.json), shrunk and moved back inside the work area when the screens changed.
/// The minimum size never exceeds the work area.</summary>
public sealed class WindowPlacement
{
    public const double FirstLaunchShare = 0.8;
    private const double MinWidth = 900, MinHeight = 560;

    public int X { get; set; }
    public int Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Maximized { get; set; }

    public static string FilePath => Path.Combine(Path.GetDirectoryName(Settings.FilePath) ?? ".", "window.json");

    public static WindowPlacement? Load()
    {
        try { return JsonSerializer.Deserialize<WindowPlacement>(File.ReadAllText(FilePath)); }
        catch { return null; }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch { /* a window that cannot be remembered is not worth an error */ }
    }

    /// <summary>Sizes and places <paramref name="window"/> before it is shown.</summary>
    public static void Apply(Window window, WindowPlacement? saved)
    {
        var screens = window.Screens;
        var screen = (saved != null ? screens.ScreenFromPoint(new PixelPoint(saved.X, saved.Y)) : null) ?? screens.Primary;
        if (screen == null)
        {
            window.Width = saved?.Width > 0 ? saved.Width : 1240;
            window.Height = saved?.Height > 0 ? saved.Height : 820;
            return;
        }
        var work = screen.WorkingArea;
        var scale = screen.Scaling;
        var workW = work.Width / scale;
        var workH = work.Height / scale;
        window.MinWidth = Math.Min(MinWidth, workW);
        window.MinHeight = Math.Min(MinHeight, workH);
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        double width, height;
        PixelPoint position;
        if (saved is { Width: > 0, Height: > 0 })
        {
            width = Math.Min(saved.Width, workW);
            height = Math.Min(saved.Height, workH);
            var x = Math.Clamp(saved.X, work.X, Math.Max(work.X, work.Right - (int)(width * scale)));
            var y = Math.Clamp(saved.Y, work.Y, Math.Max(work.Y, work.Bottom - (int)(height * scale)));
            position = new PixelPoint(x, y);
            if (saved.Maximized) window.WindowState = WindowState.Maximized;
        }
        else
        {
            width = workW * FirstLaunchShare;
            height = workH * FirstLaunchShare;
            position = new PixelPoint(work.X + (int)((work.Width - width * scale) / 2), work.Y + (int)((work.Height - height * scale) / 2));
        }
        window.Width = Math.Max(width, window.MinWidth);
        window.Height = Math.Max(height, window.MinHeight);
        window.Position = position;
    }
}
