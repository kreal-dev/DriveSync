using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DriveSync.Core;
using DriveSync.Linux.Services;
using DriveSync.Linux.ViewModels;
using Material.Icons;

namespace DriveSync.Linux.Views;

/// <summary>What differs between a folder and its copy on the drive, and the two ways to make them equal. A window of its own with
/// the main window as owner (ShowDialog); Escape and Close leave it, the two Like buttons start one pass and leave it too.</summary>
public sealed class CompareWindow : ModalWindow
{
    private const int Shown = 200;
    private readonly SyncModel _model;
    private readonly Folder _folder;
    private readonly TextBlock _status = Ui.Text("", "muted");
    private readonly Control _spinner = Ui.Spinner();
    private readonly StackPanel _summary = new() { Orientation = Orientation.Horizontal, Spacing = 8, IsVisible = false };
    private readonly StackPanel _list = new() { Spacing = 6 };
    private readonly ScrollViewer _scroll;
    private readonly TextBlock _effect = Ui.Text("");
    private readonly Button _likeComputer, _likeDrive;
    private readonly string _here, _drive;

    /// <summary>True once the counting is done and the window shows its answer.</summary>
    public bool Ready { get; private set; }

    public static CompareWindow Show(MainWindow host, SyncModel model, Folder folder)
    {
        var window = new CompareWindow(model, folder);
        _ = window.ShowDialog(host);
        return window;
    }

    private CompareWindow(SyncModel model, Folder folder) : base(Str.F("Сравнение — %@", FolderRowViewModel.FolderTitle(folder)), 660)
    {
        _model = model;
        _folder = folder;
        _here = model.SourceVolume(folder);
        _drive = model.DriveVolume;
        var title = new TextBlock { Text = Title, TextTrimming = TextTrimming.CharacterEllipsis };
        title.Classes.Add("h2");
        var paths = Ui.Text($"{Loc.Abbreviate(folder.Path)}  ↔  {model.Settings.DestinationFor(folder)}", wrap: false);
        ToolTip.SetTip(paths, paths.Text);
        var statusLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _spinner, _status } };
        _status.Text = Str.L("Сравниваю…");
        _scroll = new ScrollViewer
        {
            Content = _list, MaxHeight = 320, IsVisible = false,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        };
        _effect.IsVisible = false;

        var close = Ui.Button(Str.L("Закрыть"), false, () => Close(false));
        _likeDrive = Ui.Button(Str.F("Как на %@", _drive), false, () => MakeExact(true), MaterialIconKind.ArrowLeft);
        ToolTip.SetTip(_likeDrive, Str.F("Сделать папку на %@ точной копией папки на %@", _here, _drive));
        _likeComputer = Ui.Button(Str.F("Как на %@", _here), true, () => MakeExact(false), MaterialIconKind.ArrowRight);
        ToolTip.SetTip(_likeComputer, Str.F("Сделать папку на %@ точной копией папки на %@", _drive, _here));
        _likeComputer.IsEnabled = _likeDrive.IsEnabled = false;
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _likeDrive, _likeComputer } };
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 4, 0, 0) };
        bar.Children.Add(close);
        Grid.SetColumn(right, 2);
        bar.Children.Add(right);

        Content = new StackPanel { Margin = new Thickness(24, 22, 24, 18), Spacing = 10, Children = { title, paths, new Border { Height = 2 }, statusLine, _summary, _scroll, _effect, bar } };
        Opened += async (_, _) => await Load();
    }

    private async Task Load()
    {
        if (!_model.Settings.DestinationAvailable)
        {
            _spinner.IsVisible = false;
            _status.Text = Str.L("Диск не подключён: сравнивать не с чем.");
            Ready = true;
            return;
        }
        Stats stats;
        try { stats = await _model.Compare(_folder); }   // continues here, on the UI thread
        catch (Exception ex)
        {
            _spinner.IsVisible = false;
            _status.Text = ex.Message;
            Ready = true;
            return;
        }
        Show(stats);
        Ready = true;
    }

    private static string Count(long n) => n.ToString("N0");

    private void Show(Stats st)
    {
        _spinner.IsVisible = false;
        if (st.Errors.Count > 0 && st.PlannedCount == 0 && st.ExtraCount == 0) { _status.Text = st.Errors[0]; return; }
        if (st.PlannedCount == 0 && st.ExtraCount == 0)
        {
            _status.Text = Str.F("Папки одинаковые (файлов: %@). Делать ничего не нужно.", Count(st.Unchanged));
            return;
        }
        var onlyComputer = st.PlannedItems.Where(i => !i.Newer).ToList();
        var computerNewer = st.PlannedItems.Where(i => i.Newer && !i.TargetNewer).ToList();
        var driveNewer = st.PlannedItems.Where(i => i.Newer && i.TargetNewer).ToList();
        long onlyComputerCount = st.PlannedCount - st.ReplacedCount, differ = st.ReplacedCount;
        _status.Text = Str.F("Совпадают файлов: %@. Различия (в файлах):", Count(st.Unchanged));
        _summary.Children.Add(Ui.Pill(Str.F("Только на %@: %@", _here, Count(onlyComputerCount)), MaterialIconKind.Laptop, "accent"));
        _summary.Children.Add(Ui.Pill(Str.F("Только на %@: %@", _drive, Count(st.ExtraCount)), MaterialIconKind.Harddisk, "warning"));
        _summary.Children.Add(Ui.Pill(Str.F("Отличаются: %@", Count(differ)), MaterialIconKind.FileCompare, ""));
        _summary.IsVisible = true;

        void Group(string name, long count, IEnumerable<Control> rows, int items)
        {
            if (count == 0) return;
            var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 6, 0, 0) };
            head.Children.Add(new TextBlock { Text = name, FontWeight = FontWeight.SemiBold });
            var number = Ui.Text(Count(count));
            Grid.SetColumn(number, 1);
            head.Children.Add(number);
            _list.Children.Add(head);
            foreach (var row in rows) _list.Children.Add(row);
            if (items >= Shown) _list.Children.Add(Row(MaterialIconKind.DotsHorizontal, Str.L("и другие — показаны первые 200"), null, null, null));
        }
        Group(Str.F("Только на %@", _here), onlyComputerCount,
            onlyComputer.Select(i => Row(MaterialIconKind.Laptop, i.Path, null, null, Loc.FormatBytes(i.Size))), onlyComputer.Count);
        Group(Str.F("Только на %@", _drive), st.ExtraCount,
            st.ExtraPaths.Select(p => Row(p.EndsWith('/') ? MaterialIconKind.FolderOutline : MaterialIconKind.Harddisk, p, null, null, null)), st.ExtraPaths.Count);
        var differing = computerNewer.Concat(driveNewer).ToList();
        Group(Str.L("Отличаются"), differ, differing.Select(i =>
            Row(MaterialIconKind.FileCompare, i.Path, Str.F("новее на %@", i.TargetNewer ? _drive : _here), i.TargetNewer ? "warning" : "accent",
                $"{_here} {Loc.FormatBytes(i.Size)} · {_drive} {Loc.FormatBytes(i.TargetSize)}")), differing.Count);
        _scroll.IsVisible = true;

        // What each button would put in the Trash, said before it is pressed.
        long computerTrash = st.ExtraCount + differ, driveTrash = onlyComputerCount + differ;
        _effect.Text = Str.F("«Как на %@»: в корзину на %@ уйдёт файлов: %@. «Как на %@»: в корзину на %@ уйдёт файлов: %@. Из корзины можно вернуть нужное.",
            _here, _drive, Count(computerTrash), _drive, _here, Count(driveTrash));
        _effect.IsVisible = true;
        _likeComputer.IsEnabled = _likeDrive.IsEnabled = true;
        Default = () => MakeExact(false);
    }

    private static Control Row(MaterialIconKind icon, string path, string? tag, string? tone, string? size)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 10 };
        grid.Children.Add(Ui.Icon(icon));
        var text = new TextBlock { Text = path, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
        ToolTip.SetTip(text, path);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        if (tag != null)
        {
            var pill = Ui.Pill(tag, tone == "warning" ? MaterialIconKind.Harddisk : MaterialIconKind.Laptop, tone ?? "");
            Grid.SetColumn(pill, 2);
            grid.Children.Add(pill);
        }
        if (size != null)
        {
            var block = new TextBlock { Text = size, Classes = { "caption" }, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right, MinWidth = 56 };
            Grid.SetColumn(block, 3);
            grid.Children.Add(block);
        }
        return grid;
    }

    private void MakeExact(bool fromDrive)
    {
        if (!_likeComputer.IsEnabled) return;
        _model.MakeExact(_folder, fromDrive);
        Close(true);
    }
}
