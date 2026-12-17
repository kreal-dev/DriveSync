using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using DriveSync.Core;
using DriveSync.Linux.Controls;
using DriveSync.Linux.Services;
using DriveSync.Linux.ViewModels;
using Material.Icons;

namespace DriveSync.Linux.Views;

/// <summary>One folder's own settings in a flyout: where it lands on the drive, Add or Mirror (after a count of what would go to
/// the Trash), and Compare with Drive. Mirror turns on only after PreviewMirror and a click on "Turn On Mirror".</summary>
public sealed class FolderSettingsFlyout
{
    private readonly MainWindow _host;
    private readonly SyncModel _model;
    private readonly Folder _folder;
    private readonly Flyout _flyout;
    private readonly TextBlock _where = Ui.Text("", "muted", wrap: false);
    private readonly TextBlock _modeNote = Ui.Text("");
    private readonly TextBlock _confirmText = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12.5, FontWeight = FontWeight.Medium };
    private readonly TextBlock _confirmList = Ui.Text("");
    private readonly Button _add, _mirror, _mirrorBack;
    private readonly Button _reset, _enable;
    private Button? _compare;
    private readonly Border _confirm = new() { CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 10), IsVisible = false };
    private readonly Control _spinner = Ui.Spinner();
    private int _token;
    private int _pending;   // the mode being confirmed: 1 computer → drive, 2 drive → computer

    public Flyout Flyout => _flyout;

    public static FolderSettingsFlyout Show(Control anchor, MainWindow host, SyncModel model, Folder folder)
    {
        var panel = new FolderSettingsFlyout(host, model, folder);
        panel._flyout.ShowAt(anchor);
        return panel;
    }

    private FolderSettingsFlyout(MainWindow host, SyncModel model, Folder folder)
    {
        _host = host;
        _model = model;
        _folder = folder;
        _flyout = new Flyout { Placement = PlacementMode.LeftEdgeAlignedBottom, ShowMode = FlyoutShowMode.Standard };
        _flyout.FlyoutPresenterClasses.Add("list");

        _add = Ui.Chip(Str.L("Добавлять"), () => ChooseMode(0));
        _mirror = Ui.Chip("", () => ChooseMode(1));
        _mirrorBack = Ui.Chip("", () => ChooseMode(2));
        foreach (var chip in new[] { _add, _mirror, _mirrorBack }) chip.Margin = new Thickness(0);
        var change = Ui.Button(Str.L("Изменить…"), false, ChangeWhere);
        _reset = Ui.Button(Str.L("По умолчанию"), false, () => { _model.SetFolderDestination(_folder, null); Refresh(); });
        ToolTip.SetTip(_reset, Str.L("Копировать в корень диска, в папку с тем же именем"));
        var cancel = Ui.Button(Str.L("Отмена"), false, () => { _token++; _pending = 0; _confirm.IsVisible = false; Refresh(); });
        _enable = Ui.Button(Str.L("Включить зеркало"), true, EnableMirror);
        var compare = Ui.Button(Str.L("Сравнить с диском…"), false, Compare, MaterialIconKind.SwapHorizontal);
        _compare = compare;

        _confirm.Bind(Border.BackgroundProperty, _confirm.GetResourceObservable("Brush.WarningSoft"));
        _confirmText.Bind(TextBlock.ForegroundProperty, _confirmText.GetResourceObservable("Brush.Warning"));
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
        head.Children.Add(_spinner);
        Grid.SetColumn(_confirmText, 1);
        head.Children.Add(_confirmText);
        _confirm.Child = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                head, _confirmList,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, _enable } },
            },
        };

        var title = new TextBlock { Text = Str.F("Настройки папки — %@", FolderRowViewModel.FolderTitle(folder)), TextTrimming = TextTrimming.CharacterEllipsis };
        title.Classes.Add("h2");
        var from = Ui.Text(Loc.Abbreviate(folder.Path), wrap: false);
        ToolTip.SetTip(from, folder.Path);
        ToolTip.SetTip(_where, "");
        var root = new StackPanel { Width = 500, Spacing = 8 };
        root.Children.Add(title);
        root.Children.Add(from);
        root.Children.Add(new Border { Height = 4 });
        root.Children.Add(Ui.Section(Str.L("Куда")));
        root.Children.Add(_where);
        root.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { change, _reset } });
        root.Children.Add(new Border { Height = 4 });
        root.Children.Add(Ui.Section(Str.L("Режим")));
        root.Children.Add(new StackPanel { Orientation = Orientation.Vertical, Spacing = 6, Children = { _add, _mirror, _mirrorBack } });
        root.Children.Add(_modeNote);
        root.Children.Add(_confirm);
        root.Children.Add(new Border { Height = 4 });
        root.Children.Add(Ui.Section(Str.L("Сравнение")));
        root.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { compare } });
        _flyout.Content = root;
        Refresh();
    }

    private void Refresh()
    {
        // read on every refresh: the drive can be swapped while the flyout is open
        var here = _model.SourceVolume(_folder);
        var drive = _model.DriveVolume;
        _mirror.Content = Str.F("Зеркало: %@ → %@", here, drive);
        _mirrorBack.Content = Str.F("Зеркало: %@ → %@", drive, here);
        ToolTip.SetTip(_mirror, Str.F("Работаете на %@, %@ повторяет его", here, drive));
        ToolTip.SetTip(_mirrorBack, Str.F("Работаете на %@, %@ повторяет его", drive, here));
        if (_compare != null) ToolTip.SetTip(_compare, Str.F("Показать, чем папка на %@ и на %@ отличаются, и сделать одну точной копией другой", here, drive));
        var dest = _model.Settings.DestinationFor(_folder);
        _where.Text = _model.Settings.DestinationRoot.Length > 0 ? dest : Str.L("Диск не выбран");
        ToolTip.SetTip(_where, dest);
        _reset.IsVisible = _folder.Destination.Length > 0;
        ShowMode(_confirm.IsVisible ? _pending : !_folder.Mirror ? 0 : _folder.MirrorFromDrive ? 2 : 1);
    }

    private static string ModeNote(int mode, string here, string drive)
    {
        if (mode == 0)
            return Str.F("Добавлять: новые и изменённые файлы копируются с %@ на %@. На %@ ничего не удаляется, более новые файлы там не трогаются.", here, drive, drive);
        string from = mode == 1 ? here : drive, to = mode == 1 ? drive : here;
        return Str.F("Зеркало %@ → %@: работаете в папке на %@, а на %@ она становится такой же — новое и изменённое копируется, удалённое уходит в корзину на %@. С %@ на %@ ничего не копируется.",
            from, to, from, to, to, to, from);
    }

    private void ShowMode(int mode)
    {
        _add.Classes.Set("active", mode == 0);
        _mirror.Classes.Set("active", mode == 1);
        _mirrorBack.Classes.Set("active", mode == 2);
        _modeNote.Text = ModeNote(mode, _model.SourceVolume(_folder), _model.DriveVolume);
    }

    /// <summary>The picker and the notices are windows of their own: the flyout closes first and comes back with the new place.</summary>
    private async void ChangeWhere()
    {
        var anchor = _flyout.Target;
        _flyout.Hide();
        await _host.ChooseDestinationOf(_folder);
        if (anchor != null && anchor.IsVisible) Show(anchor, _host, _model, _folder);
    }

    private void Compare()
    {
        _flyout.Hide();
        CompareWindow.Show(_host, _model, _folder);
    }

    private void EnableMirror()
    {
        _token++;
        _confirm.IsVisible = false;
        _model.SetFolderMirror(_folder, true, _pending == 2);
        _pending = 0;
        Refresh();
    }

    private async void ChooseMode(int mode)
    {
        var current = !_folder.Mirror ? 0 : _folder.MirrorFromDrive ? 2 : 1;
        if (mode == current) { _token++; _pending = 0; _confirm.IsVisible = false; Refresh(); return; }
        if (mode == 0)
        {
            _token++;
            _pending = 0;
            _confirm.IsVisible = false;
            _model.SetFolderMirror(_folder, false);
            Refresh();
            return;
        }
        // Before a mirror removes anything: what would go, counted on the side that becomes the copy.
        var back = mode == 2;
        var target = back ? _model.SourceVolume(_folder) : _model.DriveVolume;
        var token = ++_token;
        _pending = mode;
        ShowMode(mode);
        _confirm.IsVisible = true;
        _confirmList.Text = "";
        _confirmList.IsVisible = false;
        _enable.IsEnabled = false;
        if (!_model.Settings.DestinationAvailable)
        {
            _spinner.IsVisible = false;
            _confirmText.Text = Str.F("Подключите диск: сначала посмотрю, что уйдёт в корзину на %@.", target);
            return;
        }
        _spinner.IsVisible = true;
        _confirmText.Text = Str.F("Смотрю, что уйдёт в корзину на %@…", target);
        Stats stats;
        try { stats = await _model.PreviewMirror(_folder, back); }
        catch (Exception ex)
        {
            if (token != _token) return;
            _spinner.IsVisible = false;
            _confirmText.Text = ex.Message;
            return;
        }
        if (token != _token || !_confirm.IsVisible) return;
        _spinner.IsVisible = false;
        _enable.IsEnabled = true;
        if (stats.ExtraCount == 0 && stats.ReplacedCount == 0)
        {
            _confirmText.Text = Str.F("На %@ нет лишнего: включение ничего не уберёт.", target);
            return;
        }
        var extra = stats.ExtraCount.ToString("N0");
        var bytes = Loc.FormatBytes(stats.ExtraBytes);
        var replaced = stats.ReplacedCount.ToString("N0");
        _confirmText.Text = stats.ReplacedCount == 0 ? Str.F("В корзину на %@ уйдёт лишнее: %@ (%@).", target, extra, bytes)
            : stats.ExtraCount == 0 ? Str.F("В корзину на %@ уйдут версии, которые заменятся: %@.", target, replaced)
            : Str.F("В корзину на %@ уйдёт: лишнего — %@ (%@), версий, которые заменятся, — %@.", target, extra, bytes, replaced);
        var first = stats.ExtraPaths.Take(8).ToList();
        var list = string.Join("\n", first);
        if (stats.ExtraPaths.Count > first.Count) list += "\n" + Str.F("и ещё %@", (stats.ExtraPaths.Count - first.Count).ToString("N0"));
        _confirmList.Text = list;
        _confirmList.IsVisible = list.Length > 0;
    }
}
