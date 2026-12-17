using System.Text.Json;
using System.Windows;
using DriveSync.Core;

namespace DriveSync;

/// <summary>Where the window opens: 80 % of the work area, centred, the first time; then as it was left (%APPDATA%\DriveSync\window.json),
/// always pulled back inside the work area.</summary>
public static class WindowStore
{
    private sealed record Saved(double Left, double Top, double Width, double Height, bool Maximized);

    private static string FilePath => Path.Combine(Path.GetDirectoryName(Settings.FilePath) ?? ".", "window.json");

    public static void Apply(Window w, bool useSaved)
    {
        var area = SystemParameters.WorkArea;
        w.MinWidth = Math.Min(900, area.Width);
        w.MinHeight = Math.Min(560, area.Height);
        var saved = useSaved ? Load() : null;
        double width, height, left, top;
        if (saved is null)
        {
            width = area.Width * 0.8;
            height = area.Height * 0.8;
            left = area.Left + (area.Width - width) / 2;
            top = area.Top + (area.Height - height) / 2;
        }
        else
        {
            width = Math.Clamp(saved.Width, w.MinWidth, area.Width);
            height = Math.Clamp(saved.Height, w.MinHeight, area.Height);
            left = Math.Clamp(saved.Left, area.Left, Math.Max(area.Left, area.Right - width));
            top = Math.Clamp(saved.Top, area.Top, Math.Max(area.Top, area.Bottom - height));
        }
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.Width = width;
        w.Height = height;
        w.Left = left;
        w.Top = top;
        if (saved?.Maximized == true) w.WindowState = WindowState.Maximized;
    }

    public static void Save(Window w)
    {
        try
        {
            var b = w.RestoreBounds;
            if (b.IsEmpty || double.IsInfinity(b.Width)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(new Saved(b.Left, b.Top, b.Width, b.Height, w.WindowState == WindowState.Maximized)));
        }
        catch { /* the next start opens at the default size */ }
    }

    private static Saved? Load()
    {
        try
        {
            var s = JsonSerializer.Deserialize<Saved>(File.ReadAllText(FilePath));
            return s is { Width: > 0, Height: > 0 } && !double.IsNaN(s.Left + s.Top) ? s : null;
        }
        catch { return null; }
    }
}
