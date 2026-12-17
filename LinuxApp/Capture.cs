using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DriveSync.Core;
using DriveSync.Linux.Services;
using DriveSync.Linux.ViewModels;
using DriveSync.Linux.Views;

namespace DriveSync.Linux;

/// <summary>"--capture &lt;folder&gt;": show each page, wait for its entrance animation, save a PNG, then quit. A watchdog ends a stuck run.</summary>
public static class Capture
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(45);

    public static async Task<int> RunAsync(MainWindow window, MainViewModel vm, string folder, IClassicDesktopStyleApplicationLifetime desktop)
    {
        var watchdog = new DispatcherTimer { Interval = Limit };
        watchdog.Tick += (_, _) =>
        {
            Console.Error.WriteLine("capture: timed out");
            Environment.Exit(3);
        };
        watchdog.Start();
        try
        {
            Directory.CreateDirectory(folder);
            await Task.Delay(1500);
            if (Program.CaptureFolderSettings is { } fsName)
            {
                await FolderSettingsAsync(window, vm, folder, fsName);
                return Finish(watchdog, desktop);
            }
            if (Program.CaptureCompare is { } cmpName)
            {
                await CompareAsync(window, vm, folder, cmpName);
                return Finish(watchdog, desktop);
            }
            foreach (var (page, name) in new[] { (AppPage.Folders, "folders"), (AppPage.Log, "log"), (AppPage.Settings, "settings") })
            {
                vm.Page = page;
                await Task.Delay(900);
                Save(window, Path.Combine(folder, name + ".png"));
            }
            // the end of the list: the "Add Folder…" row
            if (window.GetVisualDescendants().OfType<FoldersView>().FirstOrDefault()?.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is { } scroll)
            {
                vm.Page = AppPage.Folders;
                await Task.Delay(700);
                scroll.ScrollToEnd();
                await Task.Delay(500);
                Save(window, Path.Combine(folder, "folders-end.png"));
                scroll.ScrollToHome();
                await Task.Delay(300);
            }
            // the list of files newer on the drive, opened from the first folder that has some
            vm.Page = AppPage.Folders;
            await Task.Delay(700);
            var folders = vm.Model.Settings.Folders.Where(f => f.Enabled && f.DriveNewerCount > 0).ToList();
            var anchor = window.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Name == "ShowFiles");
            if (folders.Count > 0 && anchor != null)
            {
                var flyout = ListFlyouts.ShowNewer(anchor, vm.Model, folders);
                await Task.Delay(900);
                if (flyout?.Content is Control content && TopLevel.GetTopLevel(content) is { } popup && !ReferenceEquals(popup, window))
                    Save(popup, Path.Combine(folder, "newer.png"));
            }
            // the light theme, once: colours come from the palette resources, not from the code
            vm.SetThemeCommand.Execute("light");
            await Task.Delay(900);
            Save(window, Path.Combine(folder, "folders-light.png"));
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("capture: " + e);
            Environment.ExitCode = 1;
        }
        return Finish(watchdog, desktop);
    }

    private static int Finish(DispatcherTimer watchdog, IClassicDesktopStyleApplicationLifetime desktop)
    {
        watchdog.Stop();
        desktop.Shutdown(Environment.ExitCode);
        return Environment.ExitCode;
    }

    private static Folder? Find(MainViewModel vm, string name) =>
        vm.Model.Settings.Folders.FirstOrDefault(f => f.Name == name || FolderRowViewModel.FolderTitle(f) == name);

    /// <summary>The folder's settings flyout, open (folder-settings.png), and again with the Mirror count on its way (folder-settings-mirror.png).
    /// The mirror is not switched on.</summary>
    private static async Task FolderSettingsAsync(MainWindow window, MainViewModel vm, string folder, string name)
    {
        vm.Page = AppPage.Folders;
        await Task.Delay(700);
        var target = Find(vm, name) ?? throw new InvalidOperationException("no folder named " + name);
        var row = window.GetVisualDescendants().OfType<FolderRow>().First(r => (r.DataContext as FolderRowViewModel)?.Folder == target);
        row.BringIntoView();
        await Task.Delay(300);
        var anchor = row.FindControl<Button>("SettingsButton")!;
        var panel = FolderSettingsFlyout.Show(anchor, window, vm.Model, target);
        await Task.Delay(900);
        if (panel.Flyout.Content is Control content && TopLevel.GetTopLevel(content) is { } popup && !ReferenceEquals(popup, window))
        {
            Console.WriteLine($"folder-settings: popup {popup.Bounds.Width:0}x{popup.Bounds.Height:0}; window {window.Bounds.Width:0}x{window.Bounds.Height:0} at {window.Position}");
            var btn = anchor.PointToScreen(new Point(0, 0));
            Console.WriteLine($"folder-settings: button at {btn.X},{btn.Y} size {anchor.Bounds.Width:0}x{anchor.Bounds.Height:0}; scaling {window.RenderScaling}");
            var at = popup.PointToScreen(new Point(0, 0));
            Console.WriteLine($"folder-settings: popup at {at.X},{at.Y} (window {window.Position.X},{window.Position.Y}): {(at.X >= window.Position.X && at.Y >= window.Position.Y && at.X + popup.Bounds.Width * window.RenderScaling <= window.Position.X + window.Bounds.Width * window.RenderScaling && at.Y + popup.Bounds.Height * window.RenderScaling <= window.Position.Y + window.Bounds.Height * window.RenderScaling ? "inside the window" : "OUTSIDE the window")}");
            Save(popup, Path.Combine(folder, "folder-settings.png"));
            var chips = content.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("chip")).ToList();
            var mirror = chips.Count > 1 ? chips[1] : null;
            mirror?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(1500);
            popup = TopLevel.GetTopLevel(content) ?? popup;
            Console.WriteLine($"folder-settings: after the click open={panel.Flyout.IsOpen} popup {popup.Bounds.Width:0}x{popup.Bounds.Height:0} mirrorButton={(mirror != null)}");
            Save(popup, Path.Combine(folder, "folder-settings-mirror.png"));
            if (chips.Count > 2)
            {
                chips[2].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(1500);
                popup = TopLevel.GetTopLevel(content) ?? popup;
                Save(popup, Path.Combine(folder, "folder-settings-mirror-back.png"));
            }
        }
        else Console.Error.WriteLine("capture: the flyout did not open");
    }

    /// <summary>The Compare window of one folder, once the counting is done (compare.png).</summary>
    private static async Task CompareAsync(MainWindow window, MainViewModel vm, string folder, string name)
    {
        var target = Find(vm, name) ?? throw new InvalidOperationException("no folder named " + name);
        var dialog = CompareWindow.Show(window, vm.Model, target);
        for (var i = 0; i < 100 && !dialog.Ready; i++) await Task.Delay(200);
        await Task.Delay(700);
        Save(dialog, Path.Combine(folder, "compare.png"));
        dialog.Close(false);
    }

    private static void Save(Control control, string path)
    {
        var size = new PixelSize((int)control.Bounds.Width, (int)control.Bounds.Height);
        using var bitmap = new RenderTargetBitmap(size, new Vector(96, 96));
        bitmap.Render(control);
        bitmap.Save(path);
    }
}
