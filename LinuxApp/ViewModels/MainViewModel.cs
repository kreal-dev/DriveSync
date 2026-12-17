using System.Collections.ObjectModel;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DriveSync.Core;
using DriveSync.Linux.Controls;
using DriveSync.Linux.Services;

namespace DriveSync.Linux.ViewModels;

public enum AppPage { Folders, Log, Settings }

public sealed class LogLineViewModel
{
    public LogLineViewModel(LogLine line)
    {
        Time = line.Date.ToString("HH:mm:ss");
        Text = line.Text;
        Icon = line.Level == 2 ? "AlertOutline" : line.Level == 1 ? "CheckCircleOutline" : "InformationOutline";
        IsError = line.Level == 2;
        IsSuccess = line.Level == 1;
        IsInfo = line.Level == 0;
    }

    public string Time { get; }
    public string Text { get; }
    public string Icon { get; }
    public bool IsError { get; }
    public bool IsSuccess { get; }
    public bool IsInfo { get; }
}

/// <summary>Everything the window shows, read from the SyncModel. The model raises its events on the UI thread (it was made there);
/// every handler still goes through Dispatcher.UIThread, so a raise from a timer or watcher thread is safe too.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    public const int NavRow = 36;

    private readonly SyncModel _model;
    private string _rowsKey = "";
    private int _logCount;
    private LogLine? _logFirst;

    public MainViewModel(SyncModel model)
    {
        _model = model;
        Model = model;
        model.Changed += () => Dispatcher.UIThread.Post(Refresh);
        model.ProgressChanged += () => Dispatcher.UIThread.Post(UpdateProgress);
        Refresh();
    }

    public SyncModel Model { get; }

    public ObservableCollection<FolderRowViewModel> Rows { get; } = [];
    public ObservableCollection<LogLineViewModel> LogLines { get; } = [];

    // pages
    [ObservableProperty] private AppPage _page = AppPage.Folders;
    public bool IsFoldersPage => Page == AppPage.Folders;
    public bool IsLogPage => Page == AppPage.Log;
    public bool IsSettingsPage => Page == AppPage.Settings;
    public TransformOperations NavOffset => TransformOperations.Parse($"translateY({(int)Page * NavRow}px)");

    partial void OnPageChanged(AppPage value)
    {
        OnPropertyChanged(nameof(IsFoldersPage));
        OnPropertyChanged(nameof(IsLogPage));
        OnPropertyChanged(nameof(IsSettingsPage));
        OnPropertyChanged(nameof(NavOffset));
        Refresh();
    }

    [RelayCommand] private void Navigate(AppPage page) => Page = page;

    // the drive card
    [ObservableProperty] private string _driveName = "";
    [ObservableProperty] private string _driveDetail = "";
    [ObservableProperty] private string _drivePillText = "";
    [ObservableProperty] private string _drivePillIcon = "Check";
    [ObservableProperty] private Tone _driveTone = Tone.Muted;
    [ObservableProperty] private bool _driveBarVisible;
    [ObservableProperty] private double _driveUsed;
    [ObservableProperty] private bool _newerVisible;
    [ObservableProperty] private string _newerNote = "";
    [ObservableProperty] private string _newerTip = "";
    [ObservableProperty] private string _subtitle = "";
    [ObservableProperty] private string _changeText = "";
    [ObservableProperty] private bool _driveChosen;
    [ObservableProperty] private bool _rowsEmpty;
    [ObservableProperty] private bool _logEmpty = true;
    public bool DriveIsMuted => DriveTone == Tone.Muted;
    public bool DriveIsSuccess => DriveTone == Tone.Success;
    public bool DriveIsWarning => DriveTone == Tone.Warning;

    partial void OnDriveToneChanged(Tone value)
    {
        OnPropertyChanged(nameof(DriveIsMuted));
        OnPropertyChanged(nameof(DriveIsSuccess));
        OnPropertyChanged(nameof(DriveIsWarning));
    }

    // the sync card in the sidebar
    [ObservableProperty] private bool _running;
    [ObservableProperty] private string _statusTitle = "";
    [ObservableProperty] private string _statusDetail = "";
    [ObservableProperty] private string _statusIcon = "CheckCircleOutline";
    [ObservableProperty] private bool _statusWarn;
    [ObservableProperty] private double _progress;
    [ObservableProperty] private string _sessionText = "";
    partial void OnSessionTextChanged(string value) => OnPropertyChanged(nameof(HasSession));
    [ObservableProperty] private bool _syncEnabled;
    public bool StatusOk => !StatusWarn;
    public bool HasSession => SessionText.Length > 0;
    public bool NotRunning => !Running;
    public string SyncButtonText => Running ? Str.L("Остановить") : _model.Settings.Ready ? Str.L("Синхронизировать") : Str.L("Начать");
    // first launch: the card on the Folders page that says nothing is copied yet
    [ObservableProperty] private bool _setupVisible;
    [ObservableProperty] private string _setupText = "";
    [ObservableProperty] private bool _setupEnabled;
    public string SyncButtonIcon => Running ? "Stop" : "Sync";
    partial void OnStatusWarnChanged(bool value) => OnPropertyChanged(nameof(StatusOk));
    partial void OnRunningChanged(bool value)
    {
        OnPropertyChanged(nameof(NotRunning));
        OnPropertyChanged(nameof(SyncButtonText));
        OnPropertyChanged(nameof(SyncButtonIcon));
    }

    // settings
    [ObservableProperty] private string _destination = "";
    [ObservableProperty] private string _sourceRoot = "";
    [ObservableProperty] private bool _sourceIsCustom;
    [ObservableProperty] private bool _autoSync;
    [ObservableProperty] private bool _launchAtLogin;
    [ObservableProperty] private string _excluded = "";
    [ObservableProperty] private string _theme = "dark";
    public bool IsThemeDark => Theme == "dark";
    public bool IsThemeLight => Theme == "light";
    public bool IsThemeSystem => Theme == "system";
    public bool IsDarkNow => ThemeManager.IsDark;

    partial void OnThemeChanged(string value)
    {
        OnPropertyChanged(nameof(IsThemeDark));
        OnPropertyChanged(nameof(IsThemeLight));
        OnPropertyChanged(nameof(IsThemeSystem));
        OnPropertyChanged(nameof(IsDarkNow));
    }

    private bool _loading;

    partial void OnAutoSyncChanged(bool value)
    {
        if (!_loading && value != _model.Settings.AutoSync) _model.SetAutoSync(value);
    }

    partial void OnLaunchAtLoginChanged(bool value)
    {
        if (!_loading && value != Autostart.IsEnabled) Autostart.Set(value);
    }

    [RelayCommand]
    private void SetTheme(string theme)
    {
        _model.Settings.Theme = theme;
        _model.SaveSettings();
        Theme = theme;
        ThemeManager.Apply(theme);
        OnPropertyChanged(nameof(IsDarkNow));
    }

    [RelayCommand] private void ToggleTheme() => SetTheme(ThemeManager.IsDark ? "light" : "dark");

    /// <summary>The "Don't copy" field: names separated by commas, saved when the field is left.</summary>
    public void CommitExcluded(string text)
    {
        _model.SetExcludedText(text);
        Excluded = string.Join(", ", _model.Settings.Excluded);
    }

    [RelayCommand]
    private void ToggleSync()
    {
        if (_model.Running) _model.Stop();
        else _model.SyncAll();
    }

    [RelayCommand] private void StartSync() => _model.SyncAll();

    [RelayCommand] private void ClearLog() => _model.ClearLog();

    public void Refresh()
    {
        var s = _model.Settings;
        _loading = true;
        Running = _model.Running;
        var driveThere = s.DestinationAvailable;

        // the volume names are read on every refresh: the drive can be changed or replaced at any time
        Subtitle = Str.F("Отмеченные папки копируются с %@ на %@: новые и изменённые файлы. На %@ ничего не удаляется, кроме папок в режиме «Зеркало».",
            _model.HomeVolume, _model.DriveVolume, _model.DriveVolume);

        // the drive card
        DriveChosen = s.DestinationRoot.Length > 0;
        ChangeText = DriveChosen ? Str.L("Сменить диск") : Str.L("Выбрать диск…");
        var drive = _model.DriveName();
        if (drive is { } d)
        {
            DriveName = d.Name;
            DriveDetail = Str.F("%@  ·  свободно %@ из %@", s.DestinationRoot, Loc.FormatBytes(d.Free), Loc.FormatBytes(d.Total));
            DrivePillText = Str.L("Подключён");
            DrivePillIcon = "Check";
            DriveTone = Tone.Success;
            DriveBarVisible = d.Total > 0;
            DriveUsed = d.Total > 0 ? (double)(d.Total - d.Free) / d.Total : 0;
            var newer = _model.DriveNewerTotal;
            NewerVisible = newer > 0;
            NewerNote = Str.F("На %@ есть файлы, которых нет на %@ или они там новее: %@. Сами они не копируются.", _model.DriveVolume, _model.HomeVolume, newer);
            NewerTip = Str.F("Показать файлы, которые на %@ новее, и забрать их на %@", _model.DriveVolume, _model.HomeVolume);
        }
        else if (!DriveChosen)
        {
            NewerVisible = false;
            DriveName = Str.L("Диск не выбран");
            DriveDetail = Str.L("Нажмите «Выбрать диск…» и выберите папку на внешнем диске");
            DrivePillText = Str.L("Не выбран");
            DrivePillIcon = "HelpCircleOutline";
            DriveTone = Tone.Warning;
            DriveBarVisible = false;
        }
        else
        {
            NewerVisible = false;
            DriveName = Path.GetFileName(s.DestinationRoot.TrimEnd('/', '\\'));
            DriveDetail = Str.F("%@ — подключите диск, и отмеченные папки обновятся сами", s.DestinationRoot);
            DrivePillText = Str.L("Не подключён");
            DrivePillIcon = "Close";
            DriveTone = Tone.Warning;
            DriveBarVisible = false;
        }

        // the folder rows: rebuilt when the list of folders changes, refreshed otherwise
        var key = string.Join("\n", s.Folders.Select(f => f.Path));
        if (key != _rowsKey)
        {
            _rowsKey = key;
            Rows.Clear();
            foreach (var f in s.Folders) Rows.Add(new FolderRowViewModel(_model, f));
        }
        foreach (var row in Rows) row.Refresh();
        RowsEmpty = Rows.Count == 0;

        // the sidebar card
        if (_model.Running)
        {
            var title = _model.CurrentFolder is { } cf ? FolderRowViewModel.FolderTitle(cf) : "";
            StatusTitle = Str.F(_model.Pulling ? "Забираю: %@" : "Копирую: %@", title);
            StatusWarn = false;
        }
        else if (!driveThere)
        {
            StatusTitle = s.DestinationRoot.Length > 0 ? Str.L("Диск не подключён") : Str.L("Диск не выбран");
            StatusIcon = "HarddiskRemove";
            StatusWarn = true;
            StatusDetail = s.DestinationRoot.Length == 0 ? Str.L("Выберите папку на внешнем диске") : s.AutoSync ? Str.L("Подключите — обновлю сам") : Str.L("Автообновление выключено");
        }
        else if (!s.Ready)
        {
            StatusTitle = Str.L("Ещё не начато");
            StatusIcon = "TuneVariant";
            StatusWarn = false;
            var picked = s.Folders.Count(f => f.Enabled);
            StatusDetail = picked > 0 ? Loc.Format(Str.L("Выбрано папок: %ld").Replace("%ld", "%d"), picked) : Str.L("Отметьте папки в списке");
        }
        else
        {
            StatusTitle = s.AutoSync ? Str.L("Слежу за папками") : Str.L("Готово");
            StatusIcon = "CheckCircleOutline";
            StatusWarn = false;
            var n = s.Folders.Count(f => f.Enabled);
            StatusDetail = n > 0 ? Loc.Format(Str.L("Выбрано папок: %ld").Replace("%ld", "%d"), n) : Str.L("Отметьте папки в списке");
        }
        var ticked = s.Folders.Count(f => f.Enabled);
        SyncEnabled = _model.Running || (driveThere && (s.Ready || ticked > 0));
        SetupVisible = !s.Ready;
        SetupEnabled = driveThere && ticked > 0;
        SetupText = !driveThere
            ? Str.L("Ещё ничего не копируется. Выберите диск, отметьте папки, у каждой можно выбрать место и режим, затем нажмите «Начать синхронизацию».")
            : Str.L("Ещё ничего не копируется. Отметьте папки, у каждой можно выбрать место и режим, затем нажмите «Начать синхронизацию».");
        SessionText = _model.SessionCopied > 0 ? Str.F("За этот запуск: %lld файлов, %@", _model.SessionCopied, Loc.FormatBytes(_model.SessionBytes)) : "";
        OnPropertyChanged(nameof(SyncButtonText));

        // settings
        Destination = s.DestinationRoot;
        SourceRoot = Loc.Abbreviate(_model.SourceFolder);
        SourceIsCustom = s.SourceRoot.Length > 0;
        AutoSync = s.AutoSync;
        LaunchAtLogin = Autostart.IsEnabled;
        Excluded = string.Join(", ", s.Excluded);
        Theme = s.Theme;

        // the log
        var log = _model.Log;
        if (log.Count != _logCount || (log.Count > 0 && !ReferenceEquals(log[0], _logFirst)))
        {
            _logCount = log.Count;
            _logFirst = log.Count > 0 ? log[0] : null;
            LogLines.Clear();
            foreach (var line in log.Take(200)) LogLines.Add(new LogLineViewModel(line));
            LogEmpty = LogLines.Count == 0;
        }
        _loading = false;
        UpdateProgress();
    }

    public void UpdateProgress()
    {
        if (_model.Running)
        {
            var total = _model.TotalBytes;
            Progress = total > 0 ? (double)_model.DoneBytes / total : 0;
            StatusDetail = _model.CurrentFile.Length > 0 ? Path.GetFileName(_model.CurrentFile)
                : total > 0 ? "" : Str.L("Сравниваю с диском…");
        }
        foreach (var row in Rows) row.UpdateProgress();
    }
}
