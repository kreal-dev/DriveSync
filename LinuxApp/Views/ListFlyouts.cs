using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using DriveSync.Core;
using DriveSync.Linux.Services;
using DriveSync.Linux.ViewModels;
using Material.Icons;
using Material.Icons.Avalonia;

namespace DriveSync.Linux.Views;

/// <summary>The two lists that open on a click (never on hover): files newer on the drive, and what was not copied.
/// Each is a Flyout tied to the control that opened it; Escape or a click outside closes it.</summary>
public static class ListFlyouts
{
    public static Flyout? ShowNewer(Control anchor, SyncModel model, IReadOnlyList<Folder> folders)
    {
        if (folders.Count == 0) return null;
        var flyout = NewFlyout();
        var rows = new StackPanel { Spacing = 6 };
        long count = 0, bytes = 0;
        foreach (var f in folders)
        {
            count += f.DriveNewerCount;
            bytes += f.DriveNewerBytes;
            if (folders.Count > 1)
            {
                var take = SmallButton(Str.L("Забрать"), false, () => { flyout.Hide(); model.PullFolder(f); });
                rows.Children.Add(Group(FolderRowViewModel.FolderTitle(f), $"{f.DriveNewerCount} · {Loc.FormatBytes(f.DriveNewerBytes)}", take));
            }
            foreach (var item in f.DriveNewerItems)
                rows.Children.Add(ItemRow(item));
            var more = f.DriveNewerCount - f.DriveNewerItems.Count;
            if (more > 0) rows.Children.Add(Note(MaterialIconKind.DotsHorizontal, Str.F("и ещё %@", more)));
            if (f.DriveNewerItems.Count == 0 && f.DriveNewerCount > 0)
                rows.Children.Add(Note(MaterialIconKind.Sync, Str.L("Список появится после следующей проверки")));
        }
        var heading = folders.Count == 1
            ? Str.F("Новее на диске — %@", FolderRowViewModel.FolderTitle(folders[0])) : Str.L("Новее на диске");
        var here = model.SourceVolume(folders[0]);
        var note = Str.F("%@ · %@. «Новый» — такого файла на %@ нет; «новее» — на %@ старая версия, она уйдёт в корзину.", count, Loc.FormatBytes(bytes), here, here);
        var buttons = new List<Button>();
        if (folders.Count == 1)
        {
            var f = folders[0];
            buttons.Add(SmallButton(Str.L("Показать на диске"), false, () => OpenOnDrive(anchor, model.Settings.DestinationFor(f))));
            buttons.Add(SmallButton(Str.F("Забрать на %@: %@", here, f.DriveNewerCount), true, () => { flyout.Hide(); model.PullFolder(f); }));
        }
        else
            buttons.Add(SmallButton(Str.F("Забрать всё на %@", here), true, () =>
            {
                flyout.Hide();
                foreach (var f in folders) model.PullFolder(f);
            }));
        // Never greyed out during a pass: Take waits in the queue for the pass to end.
        flyout.Content = Panel(heading, note, rows, buttons);
        flyout.ShowAt(anchor);
        return flyout;
    }

    public static void ShowErrors(Control anchor, SyncModel model, Folder folder)
    {
        var flyout = NewFlyout();
        var rows = new StackPanel { Spacing = 6 };
        foreach (var line in folder.LastErrorList) rows.Children.Add(Note(MaterialIconKind.AlertOutline, line, danger: true));
        var more = folder.LastErrors - folder.LastErrorList.Count;
        if (more > 0) rows.Children.Add(Note(MaterialIconKind.DotsHorizontal, Str.F("и ещё %@", more)));
        if (rows.Children.Count == 0) rows.Children.Add(Note(MaterialIconKind.InformationOutline, Str.L("Подробности — в журнале")));
        var buttons = new List<Button>
        {
            SmallButton(Str.L("Открыть журнал"), false, () =>
            {
                flyout.Hide();
                if (TopLevel.GetTopLevel(anchor)?.DataContext is MainViewModel vm) vm.Page = AppPage.Log;
            }),
            SmallButton(Str.L("Повторить попытку"), true, () => { flyout.Hide(); model.SyncFolder(folder); }),
        };
        flyout.Content = Panel(Str.F("Не скопировалось — %@", FolderRowViewModel.FolderTitle(folder)),
            Str.L("Остальное на диске. Чаще всего мешает доступ к папке или имя файла, которое не принимает диск."), rows, buttons);
        flyout.ShowAt(anchor);
    }

    private static Flyout NewFlyout()
    {
        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedRight, ShowMode = FlyoutShowMode.Standard };
        flyout.FlyoutPresenterClasses.Add("list");
        return flyout;
    }

    private static Control Panel(string heading, string note, Control rows, IEnumerable<Button> buttons)
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var b in buttons) bar.Children.Add(b);
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), RowSpacing = 10, Width = 520 };
        root.Children.Add(new TextBlock { Classes = { "h2" }, Text = heading, TextTrimming = TextTrimming.CharacterEllipsis });
        var noteBlock = new TextBlock { Classes = { "caption" }, Text = note, TextWrapping = TextWrapping.Wrap };
        Grid.SetRow(noteBlock, 1);
        root.Children.Add(noteBlock);
        var scroll = new ScrollViewer { Content = rows, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetRow(scroll, 2);
        root.Children.Add(scroll);
        Grid.SetRow(bar, 3);
        root.Children.Add(bar);
        return root;
    }

    private static Control ItemRow(DriveItem item)
    {
        var tag = new Border { Classes = { "pill", item.Newer ? "warning" : "accent" }, Child = new StackPanel { Children = { new TextBlock { Text = item.Newer ? Str.L("новее") : Str.L("новый") } } } };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 10 };
        grid.Children.Add(Icon(item.Newer ? MaterialIconKind.FileClockOutline : MaterialIconKind.FilePlusOutline));
        var path = new TextBlock { Text = item.Path, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
        ToolTip.SetTip(path, item.Path);
        Grid.SetColumn(path, 1);
        grid.Children.Add(path);
        Grid.SetColumn(tag, 2);
        grid.Children.Add(tag);
        var size = new TextBlock { Text = Loc.FormatBytes(item.Size), Classes = { "caption" }, VerticalAlignment = VerticalAlignment.Center, MinWidth = 56, TextAlignment = TextAlignment.Right };
        Grid.SetColumn(size, 3);
        grid.Children.Add(size);
        return grid;
    }

    private static Control Group(string title, string detail, Control action)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 6, 0, 0) };
        grid.Children.Add(new StackPanel
        {
            Children = { new TextBlock { Text = title, FontWeight = FontWeight.SemiBold }, new TextBlock { Text = detail, Classes = { "caption" } } },
        });
        Grid.SetColumn(action, 1);
        grid.Children.Add(action);
        return grid;
    }

    private static Control Note(MaterialIconKind kind, string text, bool danger = false)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10 };
        var icon = Icon(kind, danger ? "Brush.Danger" : "Brush.TextMuted");
        grid.Children.Add(icon);
        var block = new TextBlock { Text = text, Classes = { "caption" }, TextWrapping = TextWrapping.Wrap };
        Grid.SetColumn(block, 1);
        grid.Children.Add(block);
        return grid;
    }

    private static MaterialIcon Icon(MaterialIconKind kind, string brush = "Brush.TextMuted")
    {
        var icon = new MaterialIcon { Kind = kind, Width = 15, Height = 15, VerticalAlignment = VerticalAlignment.Center };
        icon.Bind(TemplatedControl.ForegroundProperty, icon.GetResourceObservable(brush));
        return icon;
    }

    private static Button SmallButton(string text, bool primary, Action click)
    {
        var button = new Button { Content = text, VerticalAlignment = VerticalAlignment.Center };
        button.Classes.Add(primary ? "primary" : "ghost");
        button.Classes.Add("small");
        button.Click += (_, _) => click();
        return button;
    }

    private static async void OpenOnDrive(Control anchor, string path)
    {
        try
        {
            var folder = Directory.Exists(path) ? path : Path.GetDirectoryName(path) ?? path;
            if (TopLevel.GetTopLevel(anchor) is { } top) await top.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder));
        }
        catch { /* no file manager to open: nothing to show */ }
    }
}
