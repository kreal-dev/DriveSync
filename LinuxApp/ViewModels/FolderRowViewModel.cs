using System.Globalization;
using Avalonia.Media.Transformation;
using CommunityToolkit.Mvvm.ComponentModel;
using DriveSync.Core;
using DriveSync.Linux.Services;

namespace DriveSync.Linux.ViewModels;

public enum Tone { Muted, Accent, Success, Warning, Danger }

/// <summary>One folder line: what the Mac version's DSFolderRow shows, computed from the folder and the SyncModel.</summary>
public sealed partial class FolderRowViewModel : ObservableObject
{
    private readonly SyncModel _model;

    public Folder Folder { get; }
    public SyncModel Model => _model;

    public FolderRowViewModel(SyncModel model, Folder folder)
    {
        _model = model;
        Folder = folder;
        Title = FolderTitle(folder);
        Icon = FolderIcon(folder);
        Refresh();
    }

    public string Title { get; }
    public string Icon { get; }
    /// <summary>Added by hand, or gone from this computer: it can leave the list.</summary>
    [ObservableProperty] private bool _removeVisible;

    [ObservableProperty] private bool _enabled;
    [ObservableProperty] private string _pathLine = "";
    [ObservableProperty] private string _pillText = "";
    [ObservableProperty] private string _pillIcon = "Check";
    [ObservableProperty] private Tone _tone = Tone.Muted;
    [ObservableProperty] private bool _pillClickable;
    [ObservableProperty] private bool _pullVisible;
    [ObservableProperty] private bool _pullEnabled;
    [ObservableProperty] private string _pullText = "";
    [ObservableProperty] private bool _syncVisible;
    [ObservableProperty] private bool _syncEnabled;
    [ObservableProperty] private bool _barVisible;
    [ObservableProperty] private double _progress;
    [ObservableProperty] private double _rowOpacity = 1;

    public string SettingsTip => Str.L("Выбрать, куда копировать эту папку и как");
    [ObservableProperty] private string _mirrorText = "";
    public string MirrorTip => Str.L("Зеркало, всегда с этого компьютера на диск: что бы вы ни делали в папке, на диске она станет такой же — новое и изменённое копируется, удалённое уходит с диска в его корзину. С диска сюда ничего не копируется.");
    [ObservableProperty] private bool _mirrorVisible;
    public string SyncTip => Str.L("Синхронизировать эту папку сейчас");
    public string RemoveTip => Str.L("Убрать из списка (на диске ничего не удаляется)");
    [ObservableProperty] private string _pullTip = "";
    public string PillTip => PillClickable ? Str.L("Показать, что не скопировалось") : "";

    public bool IsMuted => Tone == Tone.Muted;
    public bool IsAccent => Tone == Tone.Accent;
    public bool IsSuccess => Tone == Tone.Success;
    public bool IsWarning => Tone == Tone.Warning;
    public bool IsDanger => Tone == Tone.Danger;

    partial void OnToneChanged(Tone value)
    {
        OnPropertyChanged(nameof(IsMuted));
        OnPropertyChanged(nameof(IsAccent));
        OnPropertyChanged(nameof(IsSuccess));
        OnPropertyChanged(nameof(IsWarning));
        OnPropertyChanged(nameof(IsDanger));
    }

    partial void OnPillClickableChanged(bool value) => OnPropertyChanged(nameof(PillTip));

    /// <summary>The checkbox: tick or untick the folder through the model.</summary>
    partial void OnEnabledChanged(bool value)
    {
        if (value != Folder.Enabled) _model.SetFolderEnabled(Folder, value);
    }

    public void SyncNow() => _model.SyncFolder(Folder);
    public void Remove() => _model.RemoveFolder(Folder);

    public void Refresh()
    {
        var f = Folder;
        var exists = Directory.Exists(f.Path);
        RemoveVisible = f.Custom || !exists;
        var onDrive = _model.ExistsOnDrive(f);
        var driveThere = _model.Settings.DestinationAvailable;
        var current = _model.CurrentFolder == f;
        Enabled = f.Enabled;
        MirrorVisible = f.Mirror;
        var here = _model.SourceVolume(f);
        var drive = _model.DriveVolume;
        if (f.Mirror) MirrorText = Str.F("Зеркало: %@ → %@", f.MirrorFromDrive ? drive : here, f.MirrorFromDrive ? here : drive);
        PullTip = Str.F("Показать файлы, которые на %@ новее, и забрать их на %@", drive, here);
        PathLine = $"{Loc.Abbreviate(f.Path)}  →  {_model.Settings.DestinationFor(f)}";
        SyncEnabled = f.Enabled && driveThere && !current;
        SyncVisible = f.Enabled;
        RowOpacity = f.Enabled ? 1 : 0.62;
        PullVisible = f.Enabled && driveThere && f.DriveNewerCount > 0 && !current;
        PullEnabled = !_model.Running;
        PullText = Str.F("Новее на диске: %@ · %@", f.DriveNewerCount, Loc.FormatBytes(f.DriveNewerBytes));
        PillClickable = false;
        if (!exists) SetPill(Str.F("Нет на %@", here), "HelpCircleOutline", Tone.Danger);
        else if (current && _model.Pulling) SetPill(Str.L("Забираю с диска"), "ArrowCollapseDown", Tone.Accent);
        else if (current) SetPill(Str.L("Копируется"), "Sync", Tone.Accent);
        else if (f.Enabled && _model.QueuedPaths.Contains(f.Path)) SetPill(Str.L("В очереди"), "ClockOutline", Tone.Accent);
        else if (!driveThere) SetPill(Str.L("Диск не подключён"), "HarddiskRemove", Tone.Muted);
        else if (f.Enabled && f.LastErrors > 0)
        {
            SetPill(Str.F("Ошибок: %lld", f.LastErrors), "AlertOutline", Tone.Danger);
            PillClickable = true;
        }
        else if (f.Enabled && f.LastSync != null && onDrive) SetPill(Str.L("Обновлено ") + When(f.LastSync.Value), "Check", Tone.Success);
        else if (!onDrive) SetPill(Str.L("Нет на диске"), f.Enabled ? "AlertCircleOutline" : "Harddisk", f.Enabled ? Tone.Warning : Tone.Muted);
        else if (f.Enabled) SetPill(Str.L("Ждёт синхронизации"), "ClockOutline", Tone.Muted);
        else SetPill(Str.L("Есть на диске"), "Harddisk", Tone.Muted);
        BarVisible = current;
        UpdateProgress();
    }

    public void UpdateProgress()
    {
        if (_model.CurrentFolder != Folder) return;
        var total = _model.TotalBytes;
        var v = total > 0 ? (double)_model.DoneBytes / total : 0;
        Progress = v;
        if (total > 0)
            SetPill(Str.F("%.0f%% · %@ из %@", v * 100, Loc.FormatBytes(_model.DoneBytes), Loc.FormatBytes(total)), "Sync", Tone.Accent);
    }

    private void SetPill(string text, string icon, Tone tone)
    {
        PillText = text;
        PillIcon = icon;
        Tone = tone;
    }

    /// <summary>"today 21:11", "yesterday 21:11" or "5 Dec 21:11".</summary>
    public static string When(DateTime utc)
    {
        var date = utc.Kind == DateTimeKind.Utc ? utc.ToLocalTime() : utc;
        var culture = Loc.IsRussian() ? new CultureInfo("ru-RU") : new CultureInfo("en-US");
        var format = date.Date == DateTime.Today ? Loc.L("'сегодня' HH:mm")
            : date.Date == DateTime.Today.AddDays(-1) ? Loc.L("'вчера' HH:mm") : "d MMM HH:mm";
        return date.ToString(format, culture);
    }

    public static string FolderTitle(Folder f) => f.Name switch
    {
        "Desktop" => Loc.L("Рабочий стол"),
        "Documents" => Loc.L("Документы"),
        "Downloads" => Loc.L("Загрузки"),
        "Movies" => Loc.L("Фильмы"),
        "Videos" => Loc.L("Видео"),
        "Music" => Loc.L("Музыка"),
        "Pictures" => Loc.L("Изображения"),
        _ => f.Name,
    };

    private static string FolderIcon(Folder f) => f.Name switch
    {
        "Desktop" => "MonitorDashboard",
        "Documents" => "FileDocumentOutline",
        "Downloads" => "DownloadCircleOutline",
        "Movies" or "Videos" => "MovieOpenOutline",
        "Music" => "MusicNote",
        "Pictures" => "ImageOutline",
        _ => "FolderOutline",
    };
}
