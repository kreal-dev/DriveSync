using System.Windows;
using System.Windows.Media;
using DriveSync.Core;

namespace DriveSync.ViewModels;

/// <summary>One row of the Folders page. All decisions (sync, take, remove) are the SyncModel's; this only describes the row.</summary>
public sealed class FolderVm : Bindable
{
    private readonly AppVm _app;

    public Folder Folder { get; }

    public string Title { get; private set; } = "";
    public string Glyph { get; private set; } = "\uE8B7";
    public string PathLine { get; private set; } = "";
    public bool Enabled { get; private set; }
    public double RowOpacity { get; private set; } = 1;
    public bool ShowSync { get; private set; }
    public bool SyncEnabled { get; private set; }
    public string PullTip { get; private set; } = "";
    public bool ShowPull { get; private set; }
    public bool PullEnabled { get; private set; }
    public string PullText { get; private set; } = "";
    public string PillText { get; private set; } = "";
    public string PillGlyph { get; private set; } = "";
    public Brush PillBg { get; private set; } = Brushes.Transparent;
    public Brush PillFg { get; private set; } = Brushes.Gray;
    public bool PillClickable { get; private set; }
    public bool ShowBar { get; private set; }
    public double BarValue { get; private set; }
    public bool ShowRemove => Folder.Custom || !Directory.Exists(Folder.Path);   // added by hand, or gone from this computer
    public bool ShowMirror => Folder.Mirror;
    public string MirrorText { get; private set; } = "";

    public FolderVm(AppVm app, Folder folder)
    {
        _app = app;
        Folder = folder;
        Refresh();
    }

    public static string TitleOf(Folder f) => f.Name switch
    {
        "Desktop" => T.L("Рабочий стол"),
        "Documents" => T.L("Документы"),
        "Downloads" => T.L("Загрузки"),
        "Movies" => T.L("Фильмы"),
        "Videos" => T.L("Видео"),
        "Music" => T.L("Музыка"),
        "Pictures" => T.L("Изображения"),
        _ => f.Name,
    };

    private static string GlyphOf(Folder f) => f.Name switch
    {
        "Desktop" => "\uE7F4",
        "Documents" => "\uE8A5",
        "Downloads" => "\uE896",
        "Videos" or "Movies" => "\uE714",
        "Music" => "\uE8D6",
        "Pictures" => "\uE91B",
        _ => "\uE8B7",
    };

    public void Refresh()
    {
        var m = _app.Model;
        var f = Folder;
        var exists = Directory.Exists(f.Path);
        var onDrive = m.ExistsOnDrive(f);
        var driveThere = m.Settings.DestinationAvailable;
        var current = m.CurrentFolder == f;

        Title = TitleOf(f);
        Glyph = GlyphOf(f);
        Enabled = f.Enabled;
        var here = m.SourceVolume(f);
        var drive = m.DriveVolume;
        if (f.Mirror) MirrorText = T.F("Зеркало: %@ → %@", f.MirrorFromDrive ? drive : here, f.MirrorFromDrive ? here : drive);
        PathLine = $"{Loc.Abbreviate(f.Path)}  →  {(m.Settings.DestinationRoot.Length > 0 ? m.Settings.DestinationFor(f) : T.L("Диск не выбран"))}";
        ShowSync = f.Enabled;
        SyncEnabled = f.Enabled && driveThere && !current;
        RowOpacity = f.Enabled ? 1 : 0.62;
        ShowPull = f.Enabled && driveThere && f.DriveNewerCount > 0 && !current;
        PullTip = T.F("Показать файлы, которые на %@ новее, и забрать их на %@", drive, here);
        PullEnabled = true;  // Take waits in the queue during a pass
        PullText = T.F("Новее на диске: %@ · %@", T.Count(f.DriveNewerCount), T.Bytes(f.DriveNewerBytes));
        PillClickable = false;

        if (!exists) Pill(T.F("Нет на %@", here), "\uE897", "Danger");
        else if (current && m.Pulling) Pill(T.L("Забираю с диска"), "\uE896", "Accent");
        else if (current) Pill(T.L("Копируется"), "\uE72C", "Accent");
        else if (f.Enabled && m.QueuedPaths.Contains(f.Path)) Pill(T.L("В очереди"), "\uE916", "Accent");
        else if (!driveThere) Pill(T.L("Диск не подключён"), "\uE7BA", "Muted");
        else if (f.Enabled && f.LastErrors > 0)
        {
            Pill(T.F("Ошибок: %lld", f.LastErrors), "\uE7BA", "Danger");
            PillClickable = true;
        }
        else if (f.Enabled && f.LastSync is { } at && onDrive) Pill(T.L("Обновлено ") + T.When(at), "\uE73E", "Success");
        else if (!onDrive) Pill(T.L("Нет на диске"), f.Enabled ? "\uE783" : "\uE8CE", f.Enabled ? "Warning" : "Muted");
        else if (f.Enabled) Pill(T.L("Ждёт синхронизации"), "\uE916", "Muted");
        else Pill(T.L("Есть на диске"), "\uE8CE", "Muted");

        ShowBar = current;
        Progress(false);
        Raise();
    }

    /// <summary>The running folder's percentage in its pill and bar.</summary>
    public void Progress(bool raise = true)
    {
        var m = _app.Model;
        if (m.CurrentFolder != Folder) return;
        var total = m.TotalBytes;
        BarValue = total > 0 ? (double)m.DoneBytes / total : 0;
        if (total > 0) Pill(T.F("%.0f%% · %@ из %@", BarValue * 100, T.Bytes(m.DoneBytes), T.Bytes(total)), "\uE72C", "Accent");
        if (raise) Raise();
    }

    private void Pill(string text, string glyph, string tone)
    {
        PillText = text;
        PillGlyph = glyph;
        (PillBg, PillFg) = AppVm.Tone(tone);
    }
}
