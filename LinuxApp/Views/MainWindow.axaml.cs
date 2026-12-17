using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using DriveSync.Core;
using DriveSync.Linux.Services;
using DriveSync.Linux.ViewModels;
using DriveSync.Linux.Controls;
using Material.Icons;
using Material.Icons.Avalonia;

namespace DriveSync.Linux.Views;

public sealed partial class MainWindow : Window
{
    private WindowPlacement _normal = new();

    /// <summary>Set by the app: closing the window hides it (the app lives on in the tray) unless the user chose Quit.</summary>
    public bool HideOnClose { get; set; }
    public bool Quitting { get; set; }

    public MainWindow()
    {
        AvaloniaXamlLoader.Load(this);
        PositionChanged += (_, _) => Remember();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty || e.Property == BoundsProperty) Remember();
        };
        Closing += (_, e) =>
        {
            Remember();
            _normal.Save();
            if (HideOnClose && !Quitting)
            {
                e.Cancel = true;
                Hide();
            }
        };
    }

    /// <summary>The size and place to save: only the normal (not maximized, not minimized) frame counts.</summary>
    private void Remember()
    {
        _normal.Maximized = WindowState == WindowState.Maximized;
        if (WindowState != WindowState.Normal || !IsVisible) return;
        _normal.X = Position.X;
        _normal.Y = Position.Y;
        _normal.Width = Bounds.Width;
        _normal.Height = Bounds.Height;
    }

    public void UseSavedPlacement(WindowPlacement? saved)
    {
        WindowPlacement.Apply(this, saved);
        if (saved != null) _normal = saved;
    }

    public void ShowAndRaise()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    public async void ChooseDestination()
    {
        if (DataContext is not MainViewModel vm) return;
        var options = new FolderPickerOpenOptions
        {
            Title = Str.L("Папка на внешнем диске, куда класть копии"),
            AllowMultiple = false,
            SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(StartForDrive()),
        };
        var picked = await StorageProvider.OpenFolderPickerAsync(options);
        if (picked.Count > 0 && picked[0].TryGetLocalPath() is { } path) vm.Model.SetDestination(path);
    }

    /// <summary>A drive is mounted under /media (Debian, Ubuntu...) or /run/media (Fedora, Arch...); no drive is chosen until the user picks one.</summary>
    private static string StartForDrive()
    {
        var user = Environment.UserName;
        foreach (var candidate in new[] { $"/run/media/{user}", $"/media/{user}", "/media", "/run/media" })
            if (Directory.Exists(candidate)) return candidate;
        return SyncModel.HomeFolder;
    }

    public async void ChooseFolderToAdd()
    {
        if (DataContext is not MainViewModel vm) return;
        var options = new FolderPickerOpenOptions
        {
            Title = Str.F("Папка на %@, которую копировать на %@", vm.Model.HomeVolume, vm.Model.DriveVolume),
            AllowMultiple = false,
            SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(SyncModel.HomeFolder),
        };
        var picked = await StorageProvider.OpenFolderPickerAsync(options);
        if (picked.Count > 0 && picked[0].TryGetLocalPath() is { } path) vm.Model.AddFolder(path);
    }

    /// <summary>The menu of "Change Drive": connected drives with free space, drives used before (not connected), Other Folder….</summary>
    public void ShowDriveMenu(Control anchor)
    {
        if (DataContext is not MainViewModel vm) return;
        var model = vm.Model;
        var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        var root = model.Settings.DestinationRoot;
        var drives = model.Drives();
        foreach (var d in drives)
        {
            var path = d.Path;
            var title = d.Mounted ? Str.F("%@ — свободно %@", d.Name, Loc.FormatBytes(d.Free)) : Str.F("%@ — не подключён", d.Path);
            var current = root == path || root.StartsWith(path.TrimEnd('/', '\\') + "/", StringComparison.Ordinal);
            var item = new MenuItem
            {
                Header = title,
                Icon = new MaterialIcon { Kind = current ? MaterialIconKind.Check : d.Mounted ? MaterialIconKind.Harddisk : MaterialIconKind.HarddiskRemove },
            };
            if (current) item.FontWeight = Avalonia.Media.FontWeight.SemiBold;
            item.Click += (_, _) => { if (path != model.Settings.DestinationRoot) model.SetDestination(path); };
            flyout.Items.Add(item);
        }
        if (drives.Count == 0) flyout.Items.Add(new MenuItem { Header = Str.L("Внешних дисков не видно"), IsEnabled = false });
        flyout.Items.Add(new Separator());
        var other = new MenuItem { Header = Str.L("Другая папка…"), Icon = new MaterialIcon { Kind = MaterialIconKind.FolderOpenOutline } };
        other.Click += (_, _) => ChooseDestination();
        flyout.Items.Add(other);
        flyout.ShowAt(anchor);
    }

    /// <summary>The place of one folder on the drive: a picker that has to end inside the drive, since the place is kept relative to it.</summary>
    public async Task ChooseDestinationOf(Folder folder)
    {
        if (DataContext is not MainViewModel vm) return;
        var model = vm.Model;
        if (!model.Settings.DestinationAvailable)
        {
            await Dialogs.Alert(this, Str.L("Диск не подключён"), Str.L("Подключите диск, чтобы выбрать на нём папку."));
            return;
        }
        var current = model.Settings.DestinationFor(folder);
        var options = new FolderPickerOpenOptions
        {
            Title = Str.F("Папка на диске %@, куда копировать «%@». Её содержимое не трогается, пока не включено зеркало.",
                Path.GetFileName(model.Settings.DestinationRoot.TrimEnd('/', '\\')), FolderRowViewModel.FolderTitle(folder)),
            AllowMultiple = false,
            SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(Directory.Exists(current) ? current : model.Settings.DestinationRoot),
        };
        var picked = await StorageProvider.OpenFolderPickerAsync(options);
        if (picked.Count == 0 || picked[0].TryGetLocalPath() is not { } path) return;
        var relative = model.RelativeDestination(path);
        if (relative == null)
        {
            await Dialogs.Alert(this, Str.F("Выберите папку на диске %@", Path.GetFileName(model.Settings.DestinationRoot.TrimEnd('/', '\\'))),
                Str.L("Место папки хранится относительно диска, чтобы оно переезжало вместе с ним на другой диск."));
            return;
        }
        // The folder's own name at the drive's root is the default: no need to remember it.
        model.SetFolderDestination(folder, relative == folder.Name ? null : relative);
    }

    /// <summary>The folder whose subfolders are offered under "What to copy".</summary>
    public async void ChooseSourceRoot()
    {
        if (DataContext is not MainViewModel vm) return;
        var options = new FolderPickerOpenOptions
        {
            Title = Str.L("Папка, подпапки которой предлагать в списке «Что копировать»"),
            AllowMultiple = false,
            SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(vm.Model.SourceFolder),
        };
        var picked = await StorageProvider.OpenFolderPickerAsync(options);
        if (picked.Count > 0 && picked[0].TryGetLocalPath() is { } path) vm.Model.SetSourceRoot(path);
    }

    public async void ExportSettings()
    {
        if (DataContext is not MainViewModel vm) return;
        var json = new FilePickerFileType("JSON") { Patterns = ["*.json"], MimeTypes = ["application/json"] };
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Str.L("Файл со всеми настройками: его можно импортировать здесь или на другом компьютере"),
            SuggestedFileName = Str.L("Настройки DriveSync.json"),
            DefaultExtension = "json",
            FileTypeChoices = [json],
            ShowOverwritePrompt = true,
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        try { vm.Model.ExportSettings(path); }
        catch (Exception ex) { await Dialogs.Alert(this, Str.L("Экспорт настроек…").TrimEnd('…'), ex.Message); }
    }

    /// <summary>Import replaces everything, so the file is chosen first and then the replacement is confirmed.</summary>
    public async void ImportSettings()
    {
        if (DataContext is not MainViewModel vm) return;
        var json = new FilePickerFileType("JSON") { Patterns = ["*.json"], MimeTypes = ["application/json"] };
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Str.L("Файл настроек DriveSync — экспортированный здесь или на другом компьютере"),
            AllowMultiple = false,
            FileTypeFilter = [json],
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        if (!await Dialogs.Confirm(this, Str.L("Заменить текущие настройки?"),
                Str.L("Диск, папки, их места и режимы, исключения и тема станут как в файле. Файлы на компьютере и диске не трогаются. Чтобы вернуться, сначала сделайте экспорт текущих."),
                Str.L("Заменить"), Str.L("Отмена"))) return;
        try
        {
            vm.Model.ImportSettings(path);
            ThemeManager.Apply(vm.Model.Settings.Theme);
            vm.Refresh();
        }
        catch (InvalidDataException ex) { await Dialogs.Alert(this, Str.L("Импорт настроек…").TrimEnd('…'), Loc.L(ex.Message)); }
        catch (Exception ex) { await Dialogs.Alert(this, Str.L("Импорт настроек…").TrimEnd('…'), ex.Message); }
    }

    public async void RevealSettingsFile()
    {
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(Settings.FilePath));
            if (dir != null) await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(dir));
        }
        catch { /* no file manager to open: nothing to show */ }
    }
}
