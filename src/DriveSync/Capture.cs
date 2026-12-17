using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DriveSync.Core;
using DriveSync.ViewModels;
using DriveSync.Views;

namespace DriveSync;

/// <summary>--capture &lt;folder&gt;: shows each page in turn, saves a PNG of it (folders, log, settings, newer) and quits. For screenshots in CI.
/// With --folder-settings &lt;name&gt; or --compare &lt;name&gt; it saves only that folder's popup or comparison window (folder-settings.png, compare.png).</summary>
public static class Capture
{
    public static async Task RunAsync(MainWindow window, string folder, string[] args)
    {
        Directory.CreateDirectory(folder);
        MainWindow.Capturing = true;
        var content = (FrameworkElement)window.Content;
        await Task.Delay(1500);
        // A failed shot says why in <name>.error.txt, which CI prints.
        if (Option(args, "--folder-settings") is { } settingsOf)
        {
            try { await FolderSettingsAsync(window, content, folder, settingsOf); }
            catch (Exception ex) { File.WriteAllText(Path.Combine(folder, "folder-settings.error.txt"), ex.ToString()); }
            finally { App.Quit(); }
            return;
        }
        if (Option(args, "--compare") is { } compareOf)
        {
            try { await CompareAsync(window, folder, compareOf); }
            catch (Exception ex) { File.WriteAllText(Path.Combine(folder, "compare.error.txt"), ex.ToString()); }
            finally { App.Quit(); }
            return;
        }
        string[] names = ["folders", "log", "settings"];
        for (var i = 0; i < names.Length; i++)
        {
            window.ShowPage(i);
            await Task.Delay(1200);
            Save(Render(content), Path.Combine(folder, names[i] + ".png"));
        }

        // The popup is a window of its own: its content is drawn over the page at the place it opens.
        window.ShowPage(0);
        await Task.Delay(800);
        if (window.FoldersPage.OpenNewerForCapture())
        {
            await Task.Delay(900);
            try { SavePopupOver(window, content, Path.Combine(folder, "newer.png")); }
            catch (Exception ex) { File.WriteAllText(Path.Combine(folder, "newer.error.txt"), ex.ToString()); }
        }
        App.Quit();
    }

    private static string? Option(string[] args, string name)
    {
        var at = Array.FindIndex(args, a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
        return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
    }

    private static Folder? Find(MainWindow window, string name) =>
        window.Vm.Model.Settings.Folders.FirstOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || FolderVm.TitleOf(f).Equals(name, StringComparison.OrdinalIgnoreCase));

    private static async Task FolderSettingsAsync(MainWindow window, FrameworkElement content, string folder, string name)
    {
        window.ShowPage(0);
        await Task.Delay(800);
        if (Find(window, name) is not { } f) throw new InvalidOperationException($"no folder named {name}");
        window.OpenFolderSettingsForCapture(f);
        await Task.Delay(900);
        SavePopupOver(window, content, Path.Combine(folder, "folder-settings.png"));
    }

    private static async Task CompareAsync(MainWindow window, string folder, string name)
    {
        if (Find(window, name) is not { } f) throw new InvalidOperationException($"no folder named {name}");
        var compare = window.CreateCompare(f);
        compare.Show();  // not modal here: the capture goes on
        await compare.Vm.Loaded;
        await Task.Delay(900);
        Save(RenderWindow(compare), Path.Combine(folder, "compare.png"));
        compare.Close();
    }

    /// <summary>The popup is a window of its own: its content is drawn over the page at the place it opens.</summary>
    private static void SavePopupOver(MainWindow window, FrameworkElement content, string path)
    {
        if (window.OpenPopup is not { Child: FrameworkElement child, PlacementTarget: FrameworkElement anchor } popup)
            throw new InvalidOperationException("the popup is not open: nothing to draw");
        var page = Render(content);
        var pop = Render(child);
        var origin = anchor.TransformToAncestor(content).Transform(new Point(popup.HorizontalOffset, anchor.ActualHeight));
        var x = Math.Clamp(origin.X, 0, Math.Max(0, content.ActualWidth - child.ActualWidth));
        var y = Math.Clamp(origin.Y, 0, Math.Max(0, content.ActualHeight - child.ActualHeight));
        var dpi = VisualTreeHelper.GetDpi(content);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(page, new Rect(0, 0, content.ActualWidth, content.ActualHeight));
            dc.DrawImage(pop, new Rect(x, y, child.ActualWidth, child.ActualHeight));
        }
        var target = new RenderTargetBitmap(page.PixelWidth, page.PixelHeight, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        target.Render(visual);
        Save(target, path);
    }

    /// <summary>A whole window as it looks: its background, then its content through a brush, so a margin on the
    /// content does not shift the picture (RenderTargetBitmap draws an element at its offset in the parent).</summary>
    private static RenderTargetBitmap RenderWindow(Window window)
    {
        var root = (FrameworkElement)window.Content;
        var width = window.ActualWidth > 0 ? ((FrameworkElement)VisualTreeHelper.GetChild(window, 0)).ActualWidth : root.ActualWidth;
        var height = ((FrameworkElement)VisualTreeHelper.GetChild(window, 0)).ActualHeight;
        var dpi = VisualTreeHelper.GetDpi(root);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var whole = (Visual)VisualTreeHelper.GetChild(window, 0);
            dc.DrawRectangle(window.Background ?? Brushes.Transparent, null, new Rect(0, 0, width, height));
            dc.DrawRectangle(new VisualBrush(whole), null, new Rect(0, 0, width, height));
        }
        var bitmap = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(width * dpi.DpiScaleX)), Math.Max(1, (int)Math.Ceiling(height * dpi.DpiScaleY)),
                                            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }

    private static RenderTargetBitmap Render(FrameworkElement element)
    {
        var dpi = VisualTreeHelper.GetDpi(element);
        var bitmap = new RenderTargetBitmap(
            Math.Max(1, (int)Math.Ceiling(element.ActualWidth * dpi.DpiScaleX)), Math.Max(1, (int)Math.Ceiling(element.ActualHeight * dpi.DpiScaleY)),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(element);
        return bitmap;
    }

    private static void Save(BitmapSource bitmap, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
