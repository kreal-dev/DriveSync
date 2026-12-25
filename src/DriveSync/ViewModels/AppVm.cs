using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using DriveSync.Controls;
using DriveSync.Core;
using Microsoft.Win32;
using DriveSync.Views;

namespace DriveSync.ViewModels;

/// <summary>The window's state, read from the SyncModel. The model raises its events on any thread: every change is posted to the UI thread first.</summary>
public sealed class AppVm : Bindable, IDisposable
{
    public const int PageFolders = 0, PageLog = 1, PageSettings = 2;
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private readonly Dispatcher _ui = Application.Current.Dispatcher;
    private int _refreshPosted, _progressPosted;
    private string _foldersKey = "\0";
    private int _logCount = -1;
    private LogLine? _logFirst;
    private bool _disposed;

    public SyncModel Model { get; }
    public ObservableCollection<FolderVm> Folders { get; } = [];
    public ObservableCollection<LogVm> LogLines { get; } = [];

    /// <summary>The page shown (0 Folders, 1 Log, 2 Settings).</summary>
    public int CurrentPage { get; set; }
    public event Action? Refreshed;
    public event Action<ListVm, FrameworkElement>? ListRequested;

    // sidebar card
    public bool IsRunning { get; private set; }
    public string StatusTitle { get; private set; } = "";
    public string StatusDetail { get; private set; } = "";
    public string StatusGlyph { get; private set; } = "\uE73E";
    public Brush StatusBrush { get; private set; } = Brushes.Gray;
    public double BarValue { get; private set; }
    public bool SyncEnabled { get; private set; }
    public string SyncText { get; private set; } = "";
    // first launch: the card on the Folders page that says nothing is copied yet
    public bool SetupVisible { get; private set; }
    public bool SetupEnabled { get; private set; }
    public string SetupText { get; private set; } = "";
    public string SessionText { get; private set; } = "";
    public bool ShowSession => SessionText.Length > 0;

    public string FoldersSubtitle { get; private set; } = "";
    public string NewerTip { get; private set; } = "";

    // drive card
    public string DriveName { get; private set; } = "";
    public string DriveDetail { get; private set; } = "";
    public string DrivePillText { get; private set; } = "";
    public string DrivePillGlyph { get; private set; } = "";
    public Brush DrivePillBg { get; private set; } = Brushes.Transparent;
    public Brush DrivePillFg { get; private set; } = Brushes.Gray;
    public bool DriveChosen { get; private set; }
    public bool ShowDriveBar { get; private set; }
    public double DriveBarValue { get; private set; }
    public bool HasNewer { get; private set; }
    public string NewerNote { get; private set; } = "";
    public bool ShowEmptyFolders { get; private set; }
    public bool ShowEmptyLog { get; private set; }

    // settings
    public string DestinationPath => Model.Settings.DestinationRoot.Length > 0 ? Model.Settings.DestinationRoot : T.L("Не выбран");
    public bool IsDark => ThemeManager.IsDark;
    public string Theme => Model.Settings.Theme;

    public bool AutoSync
    {
        get => Model.Settings.AutoSync;
        set { if (value != Model.Settings.AutoSync) Model.SetAutoSync(value); }
    }

    public bool LaunchAtLogin
    {
        get
        {
            try { using var key = Registry.CurrentUser.OpenSubKey(RunKey); return key?.GetValue("DriveSync") is string; }
            catch { return false; }
        }
        set
        {
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(RunKey);
                if (value && Environment.ProcessPath is { } exe) key.SetValue("DriveSync", $"\"{exe}\"");
                else key.DeleteValue("DriveSync", false);
            }
            catch { /* the key is the user's own; if it cannot be written the switch stays as it was */ }
        }
    }

    public string ExcludedText
    {
        get => string.Join(", ", Model.Settings.Excluded);
        set => Model.SetExcludedText(value ?? "");
    }

    public AppVm(SyncModel model)
    {
        Model = model;
        // A mirror about to remove most of a copy asks first: a source that went away looks the same as one emptied on purpose.
        model.MassTrashHeld += (folder, stats) => _ui.BeginInvoke(() =>
        {
            if (_disposed) return;
            var (title, text, confirm) = Model.MassTrashQuestion(folder, stats);
            var owner = Application.Current?.MainWindow is { IsVisible: true } window ? window : null;
            if (ConfirmDialog.Ask(owner, title, text, confirm)) Model.TrashHeldExtras(folder);
        });
        model.Changed += () =>
        {
            if (Interlocked.Exchange(ref _refreshPosted, 1) == 0)
                _ui.BeginInvoke(() => { Interlocked.Exchange(ref _refreshPosted, 0); if (!_disposed) Refresh(); });
        };
        model.ProgressChanged += () =>
        {
            if (Interlocked.Exchange(ref _progressPosted, 1) == 0)
                _ui.BeginInvoke(() => { Interlocked.Exchange(ref _progressPosted, 0); if (!_disposed) RefreshProgress(); });
        };
        ThemeManager.Changed += () => _ui.BeginInvoke(Refresh);
        Refresh();
    }

    public static (Brush Bg, Brush Fg) Tone(string tone)
    {
        static Brush Find(string key) => (Brush)Application.Current.FindResource(key);
        return tone switch
        {
            "Accent" => (Find("Brush.AccentSoft"), Find("Brush.Accent")),
            "Success" => (Find("Brush.SuccessSoft"), Find("Brush.Success")),
            "Danger" => (Find("Brush.DangerSoft"), Find("Brush.Danger")),
            "Warning" => (Find("Brush.WarningSoft"), Find("Brush.Warning")),
            _ => (Find("Brush.Inset"), Find("Brush.TextMuted")),
        };
    }

    private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    public void Refresh()
    {
        var m = Model;
        var s = m.Settings;
        var running = m.Running;
        var available = s.DestinationAvailable;
        IsRunning = running;

        if (running)
        {
            StatusTitle = T.F(m.Pulling ? "Забираю: %@" : "Копирую: %@", m.CurrentFolder is { } cf ? FolderVm.TitleOf(cf) : "");
            StatusGlyph = "\uE72C";
            StatusBrush = Res("Brush.Accent");
        }
        else if (!available)
        {
            StatusTitle = s.DestinationRoot.Length > 0 ? T.L("Диск не подключён") : T.L("Диск не выбран");
            StatusGlyph = "\uE7BA";
            StatusBrush = Res("Brush.Warning");
            StatusDetail = s.DestinationRoot.Length == 0 ? T.L("Выберите папку на внешнем диске") : s.AutoSync ? T.L("Подключите — обновлю сам") : T.L("Автообновление выключено");
        }
        else if (!s.Ready)
        {
            StatusTitle = T.L("Ещё не начато");
            StatusGlyph = "\uE9E9";
            StatusBrush = Res("Brush.Accent");
            var picked = s.Folders.Count(f => f.Enabled);
            StatusDetail = picked > 0 ? T.F("Выбрано папок: %ld", picked) : T.L("Отметьте папки в списке");
        }
        else
        {
            StatusTitle = s.AutoSync ? T.L("Слежу за папками") : T.L("Готово");
            StatusGlyph = "\uE73E";
            StatusBrush = Res("Brush.Success");
            var n = s.Folders.Count(f => f.Enabled);
            StatusDetail = n > 0 ? T.F("Выбрано папок: %ld", n) : T.L("Отметьте папки в списке");
        }
        var ticked = s.Folders.Count(f => f.Enabled);
        SyncEnabled = running || (available && (s.Ready || ticked > 0));
        SyncText = s.Ready ? T.L("Синхронизировать") : T.L("Начать");
        SetupVisible = !s.Ready;
        SetupEnabled = available && ticked > 0;
        SetupText = !available
            ? T.L("Ещё ничего не копируется. Выберите диск, отметьте папки, у каждой можно выбрать место и режим, затем нажмите «Начать синхронизацию».")
            : T.L("Ещё ничего не копируется. Отметьте папки, у каждой можно выбрать место и режим, затем нажмите «Начать синхронизацию».");
        SessionText = m.SessionCopied > 0 ? T.F("За этот запуск: %lld файлов, %@", m.SessionCopied, T.Bytes(m.SessionBytes)) : "";
        RefreshDrive();
        RefreshFolders();
        RefreshLog();
        RefreshProgressCore();
        Raise();
        Refreshed?.Invoke();
    }

    private void RefreshDrive()
    {
        var s = Model.Settings;
        DriveChosen = s.DestinationRoot.Length > 0;
        HasNewer = false;
        FoldersSubtitle = T.F("Отмеченные папки копируются с %@ на %@: новые и изменённые файлы. На %@ ничего не удаляется, кроме папок в режиме «Зеркало».", Model.HomeVolume, Model.DriveVolume, Model.DriveVolume);
        NewerTip = T.F("Показать файлы, которые на %@ новее, и забрать их на %@", Model.DriveVolume, Model.HomeVolume);
        if (Model.DriveName() is { } v)
        {
            DriveName = v.Name.Length > 0 ? v.Name : Path.GetFileName(s.DestinationRoot.TrimEnd('/', '\\'));
            DriveDetail = T.F("%@  ·  свободно %@ из %@", s.DestinationRoot, T.Bytes(v.Free), T.Bytes(v.Total));
            (DrivePillBg, DrivePillFg) = Tone("Success");
            DrivePillText = T.L("Подключён");
            DrivePillGlyph = "\uE73E";
            ShowDriveBar = v.Total > 0;
            DriveBarValue = v.Total > 0 ? (double)(v.Total - v.Free) / v.Total : 0;
            var newer = Model.DriveNewerTotal;
            HasNewer = newer > 0;
            NewerNote = T.F("На %@ есть файлы, которых нет на %@ или они там новее: %@. Сами они не копируются.", Model.DriveVolume, Model.HomeVolume, T.Count(newer));
        }
        else if (!DriveChosen)
        {
            DriveName = T.L("Диск не выбран");
            DriveDetail = T.L("Нажмите «Выбрать диск…» и выберите папку на внешнем диске");
            (DrivePillBg, DrivePillFg) = Tone("Warning");
            DrivePillText = T.L("Не выбран");
            DrivePillGlyph = "\uE897";
            ShowDriveBar = false;
        }
        else
        {
            DriveName = Path.GetFileName(s.DestinationRoot.TrimEnd('/', '\\')) is { Length: > 0 } n ? n : s.DestinationRoot;
            DriveDetail = T.F("%@ — подключите диск, и отмеченные папки обновятся сами", s.DestinationRoot);
            (DrivePillBg, DrivePillFg) = Tone("Warning");
            DrivePillText = T.L("Не подключён");
            DrivePillGlyph = "\uE711";
            ShowDriveBar = false;
        }
    }

    private void RefreshFolders()
    {
        var key = string.Join("\n", Model.Settings.Folders.Select(f => f.Path));
        if (key != _foldersKey)
        {
            _foldersKey = key;
            Folders.Clear();
            foreach (var f in Model.Settings.Folders) Folders.Add(new FolderVm(this, f));
        }
        else foreach (var row in Folders) row.Refresh();
        ShowEmptyFolders = Folders.Count == 0;
    }

    private void RefreshLog()
    {
        var log = Model.Log;
        ShowEmptyLog = log.Count == 0;
        if (log.Count == _logCount && (log.Count == 0 || ReferenceEquals(log[0], _logFirst))) return;
        _logCount = log.Count;
        _logFirst = log.Count > 0 ? log[0] : null;
        LogLines.Clear();
        foreach (var line in log.Take(200))
            LogLines.Add(new LogVm
            {
                Time = line.Date.ToString("HH:mm:ss"),
                Text = line.Text,
                Glyph = line.Level == 2 ? "\uE7BA" : line.Level == 1 ? "\uE73E" : "\uE946",
                GlyphBrush = Res(line.Level == 2 ? "Brush.Danger" : line.Level == 1 ? "Brush.Success" : "Brush.TextMuted"),
            });
    }

    public void RefreshProgress()
    {
        RefreshProgressCore();
        Raise();
    }

    private void RefreshProgressCore()
    {
        var m = Model;
        if (m.Running)
        {
            BarValue = m.TotalBytes > 0 ? (double)m.DoneBytes / m.TotalBytes : 0;
            var file = m.CurrentFile;
            StatusDetail = file.Length > 0 ? Path.GetFileName(file) : m.TotalBytes > 0 ? "" : T.L("Сравниваю с диском…");
        }
        foreach (var row in Folders) row.Progress();
    }

    // ───────────── actions: every decision is the SyncModel's ─────────────

    public void ToggleSync()
    {
        if (Model.Running) Model.Stop(); else Model.SyncAll();
        Refresh();
    }

    public void SetEnabled(FolderVm row, bool on) => Model.SetFolderEnabled(row.Folder, on);
    public void SyncFolder(FolderVm row) => Model.SyncFolder(row.Folder);
    public void Remove(FolderVm row) => Model.RemoveFolder(row.Folder);
    public void ClearLog() => Model.ClearLog();

    public void SetTheme(string theme)
    {
        Model.Settings.Theme = theme;
        Model.SaveSettings();
        ThemeManager.Apply(theme);
        Refresh();
    }

    public void ToggleTheme() => SetTheme(ThemeManager.IsDark ? "light" : "dark");

    public void ChooseDestination(Window owner)
    {
        var dialog = new OpenFolderDialog { Title = T.L("Папка на внешнем диске, куда класть копии"), Multiselect = false };
        if (Model.Settings.DestinationAvailable) dialog.InitialDirectory = Model.Settings.DestinationRoot;
        if (dialog.ShowDialog(owner) == true) Model.SetDestination(dialog.FolderName);
    }

    public void ChooseFolderToAdd(Window owner)
    {
        var dialog = new OpenFolderDialog { Title = T.F("Папка на %@, которую копировать на %@", Model.HomeVolume, Model.DriveVolume), Multiselect = false, InitialDirectory = SyncModel.HomeFolder };
        if (dialog.ShowDialog(owner) == true) Model.AddFolder(dialog.FolderName);
    }

    // ───────────── popups ─────────────

    private static void Reveal(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch { /* the folder is gone: nothing to show */ }
    }

    public void ShowNewer(IReadOnlyList<Folder> folders, FrameworkElement anchor)
    {
        if (folders.Count == 0) return;
        ListVm? vm = null;
        var rows = new List<ListRowVm>();
        long count = 0, bytes = 0;
        string? here = null;
        var (newBg, newFg) = Tone("Accent");
        var (olderBg, olderFg) = Tone("Warning");
        foreach (var f in folders)
        {
            here ??= Model.SourceVolume(f);
            count += f.DriveNewerCount;
            bytes += f.DriveNewerBytes;
            if (folders.Count > 1)
            {
                var folder = f;
                rows.Add(new ListRowVm
                {
                    IsHeader = true,
                    Text = FolderVm.TitleOf(f),
                    Detail = $"{T.Count(f.DriveNewerCount)} · {T.Bytes(f.DriveNewerBytes)}",
                    ButtonText = T.L("Забрать"),
                    ButtonAction = () => { vm?.Close(); Model.PullFolder(folder); },
                });
            }
            foreach (var item in f.DriveNewerItems)
                rows.Add(new ListRowVm
                {
                    Glyph = item.Newer ? "\uE81C" : "\uE710",
                    GlyphBrush = Res("Brush.TextMuted"),
                    Text = item.Path,
                    Tag = item.Newer ? T.L("новее") : T.L("новый"),
                    TagBg = item.Newer ? olderBg : newBg,
                    TagFg = item.Newer ? olderFg : newFg,
                    Value = T.Bytes(item.Size),
                });
            var more = f.DriveNewerCount - f.DriveNewerItems.Count;
            if (more > 0)
                rows.Add(new ListRowVm { Glyph = "\uE712", GlyphBrush = Res("Brush.TextFaint"), Text = T.F("и ещё %@", T.Count(more)) });
            if (f.DriveNewerItems.Count == 0 && f.DriveNewerCount > 0)
                rows.Add(new ListRowVm { Glyph = "\uE72C", GlyphBrush = Res("Brush.TextFaint"), Text = T.L("Список появится после следующей проверки") });
        }

        var buttons = new List<ListButtonVm>();
        var idle = !Model.Running;
        if (folders.Count == 1)
        {
            var f = folders[0];
            buttons.Add(new ListButtonVm { Text = T.L("Показать на диске"), Action = () => Reveal(Model.Settings.DestinationFor(f)) });
            buttons.Add(new ListButtonVm
            {
                Text = T.F("Забрать на %@: %@", here ?? "", T.Count(f.DriveNewerCount)),
                Primary = true,
                Enabled = idle,
                Action = () => { vm?.Close(); Model.PullFolder(f); },
            });
        }
        else
        {
            buttons.Add(new ListButtonVm
            {
                Text = T.F("Забрать всё на %@", here ?? ""),
                Primary = true,
                Enabled = idle,
                Action = () => { vm?.Close(); foreach (var f in folders) Model.PullFolder(f); },
            });
        }

        vm = new ListVm
        {
            Heading = folders.Count == 1 ? T.F("Новее на диске — %@", FolderVm.TitleOf(folders[0])) : T.L("Новее на диске"),
            Note = T.F("%@ · %@. «Новый» — такого файла на %@ нет; «новее» — на %@ старая версия, она уйдёт в корзину.", T.Count(count), T.Bytes(bytes), here ?? "", here ?? ""),
            Rows = rows,
            Buttons = buttons,
        };
        ListRequested?.Invoke(vm, anchor);
    }

    public void ShowNewerAll(FrameworkElement anchor) =>
        ShowNewer(Model.Settings.Folders.Where(f => f.Enabled && f.DriveNewerCount > 0).ToList(), anchor);

    public void ShowErrors(Folder folder, FrameworkElement anchor)
    {
        ListVm? vm = null;
        var rows = new List<ListRowVm>();
        foreach (var line in folder.LastErrorList)
            rows.Add(new ListRowVm { Glyph = "\uE7BA", GlyphBrush = Res("Brush.Danger"), Text = line });
        var more = folder.LastErrors - folder.LastErrorList.Count;
        if (more > 0) rows.Add(new ListRowVm { Glyph = "\uE712", GlyphBrush = Res("Brush.TextFaint"), Text = T.F("и ещё %@", T.Count(more)) });
        if (rows.Count == 0) rows.Add(new ListRowVm { Glyph = "\uE946", GlyphBrush = Res("Brush.TextFaint"), Text = T.L("Подробности — в журнале") });
        vm = new ListVm
        {
            Heading = T.F("Не скопировалось — %@", FolderVm.TitleOf(folder)),
            Note = T.L("Остальное на диске. Чаще всего мешает доступ к папке или имя файла, которое не принимает диск."),
            Rows = rows,
            Buttons =
            [
                new ListButtonVm { Text = T.L("Открыть журнал"), Action = () => { vm?.Close(); CurrentPage = PageLog; Raise(); PageRequested?.Invoke(PageLog); } },
                new ListButtonVm { Text = T.L("Повторить попытку"), Primary = true, Action = () => { vm?.Close(); Model.SyncFolder(folder); } },
            ],
        };
        ListRequested?.Invoke(vm, anchor);
    }

    public event Action<int>? PageRequested;
    public event Action<Folder, FrameworkElement>? FolderSettingsRequested;
    public event Action<Folder>? CompareRequested;

    // ───────────── folder settings, compare, drive, settings file ─────────────

    public void ShowFolderSettings(Folder folder, FrameworkElement anchor) => FolderSettingsRequested?.Invoke(folder, anchor);
    public void OpenCompare(Folder folder) => CompareRequested?.Invoke(folder);

    public static void Message(Window? owner, string text, MessageBoxImage icon = MessageBoxImage.Information)
    {
        if (owner is not null) MessageBox.Show(owner, text, "DriveSync", MessageBoxButton.OK, icon);
        else MessageBox.Show(text, "DriveSync", MessageBoxButton.OK, icon);
    }

    /// <summary>The drive's name for a sentence: its label, else its root.</summary>
    public string DriveLabel()
    {
        var root = Model.Settings.DestinationRoot;
        if (Model.DriveName() is { Name.Length: > 0 } v) return v.Name;
        var last = Path.GetFileName(root.TrimEnd('/', '\\'));
        return last.Length > 0 ? last : root;
    }

    /// <summary>Picks where a folder lands, inside the drive only. The path goes to the model as the dialog gives it.</summary>
    public bool ChooseFolderDestination(Window? owner, Folder folder)
    {
        var s = Model.Settings;
        if (!s.DestinationAvailable)
        {
            Message(owner, T.L("Подключите диск, чтобы выбрать на нём папку."));
            return false;
        }
        var current = s.DestinationFor(folder);
        var dialog = new OpenFolderDialog
        {
            Title = T.F("Выберите папку на диске %@", DriveLabel()),
            Multiselect = false,
            InitialDirectory = Directory.Exists(current) ? current : s.DestinationRoot,
        };
        if ((owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner)) != true) return false;
        var relative = Model.RelativeDestination(dialog.FolderName);
        if (relative is null)
        {
            Message(owner, T.F("Выберите папку на диске %@", DriveLabel()), MessageBoxImage.Warning);
            return false;
        }
        Model.SetFolderDestination(folder, relative);
        return true;
    }

    public string SourceRootPath => Loc.Abbreviate(Model.Settings.EffectiveSourceRoot);
    public bool SourceIsCustom => Model.Settings.SourceRoot.Length > 0;

    public void ChooseSourceRoot(Window owner)
    {
        var dialog = new OpenFolderDialog { Title = T.L("Папка, подпапки которой предлагать в списке «Что копировать»"), Multiselect = false };
        if (Directory.Exists(Model.SourceFolder)) dialog.InitialDirectory = Model.SourceFolder;
        if (dialog.ShowDialog(owner) == true) Model.SetSourceRoot(dialog.FolderName);
    }

    public void UseHomeAsSource() => Model.SetSourceRoot(SyncModel.HomeFolder);

    public void ExportSettings(Window owner)
    {
        var dialog = new SaveFileDialog
        {
            FileName = T.L("Настройки DriveSync.json"),
            Filter = "JSON (*.json)|*.json",
            DefaultExt = ".json",
            Title = T.L("Файл со всеми настройками: его можно импортировать здесь или на другом компьютере"),
        };
        if (dialog.ShowDialog(owner) != true) return;
        try { Model.ExportSettings(dialog.FileName); }
        catch (Exception ex) { Message(owner, ex.Message, MessageBoxImage.Error); }
    }

    public void ImportSettings(Window owner)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "JSON (*.json)|*.json",
            Title = T.L("Файл настроек DriveSync — экспортированный здесь или на другом компьютере"),
        };
        if (dialog.ShowDialog(owner) != true) return;
        if (!ConfirmDialog.Ask(owner, T.L("Заменить текущие настройки?"),
                T.L("Диск, папки, их места и режимы, исключения и тема станут как в файле. Файлы на компьютере и диске не трогаются. Чтобы вернуться, сначала сделайте экспорт текущих."),
                T.L("Заменить"))) return;
        try
        {
            Model.ImportSettings(dialog.FileName);
            ThemeManager.Apply(Model.Settings.Theme);
            Refresh();
        }
        catch (InvalidDataException ex) { Message(owner, T.L(ex.Message), MessageBoxImage.Warning); }
        catch (Exception ex) { Message(owner, ex.Message, MessageBoxImage.Error); }
    }

    public static void ShowSettingsFile()
    {
        var path = Settings.FilePath;
        try
        {
            if (File.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            else if (Path.GetDirectoryName(path) is { } dir && Directory.Exists(dir)) Reveal(dir);
        }
        catch { /* Explorer is not there: nothing to show */ }
    }

    public void Dispose() => _disposed = true;
}
