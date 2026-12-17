using System.Windows.Media;
using DriveSync.Core;

namespace DriveSync.ViewModels;

/// <summary>What differs between a folder and its copy on the drive, and the two ways to make them equal. The count runs off the UI thread.</summary>
public sealed class CompareVm : Bindable
{
    private readonly AppVm _app;
    private string _status = T.L("Сравниваю…");
    private bool _busy, _ready, _hasDiff;
    private IReadOnlyList<ListRowVm> _rows = [];
    private readonly string _here, _drive;
    private string _onlyComputer = "", _onlyDrive = "", _differ = "", _effect = "";

    public Folder Folder { get; }
    /// <summary>Set by the window.</summary>
    public Action Close { get; set; } = () => { };
    /// <summary>Done when the count has been shown.</summary>
    public Task Loaded { get; private set; } = Task.CompletedTask;

    public CompareVm(AppVm app, Folder folder)
    {
        _app = app;
        Folder = folder;
        _here = app.Model.SourceVolume(folder);
        _drive = app.Model.DriveVolume;
        var s = app.Model.Settings;
        Heading = T.F("Сравнение — %@", FolderVm.TitleOf(folder));
        PathsLine = $"{Loc.Abbreviate(folder.Path)}  ↔  {Loc.Abbreviate(s.DestinationFor(folder))}";
        _busy = s.DestinationAvailable;
        if (!s.DestinationAvailable) _status = T.L("Диск не подключён: сравнивать не с чем.");
    }

    public string Heading { get; }
    public string LikeHereText => T.F("Как на %@", _here);
    public string LikeDriveText => T.F("Как на %@", _drive);
    public string LikeHereTip => T.F("Сделать папку на %@ точной копией папки на %@", _drive, _here);
    public string LikeDriveTip => T.F("Сделать папку на %@ точной копией папки на %@", _here, _drive);
    public string PathsLine { get; }
    public string Status => _status;
    public bool Busy => _busy;
    public bool HasDiff => _hasDiff;
    public bool Ready => _ready;
    public IReadOnlyList<ListRowVm> Rows => _rows;
    public string OnlyComputerText => _onlyComputer;
    public string OnlyDriveText => _onlyDrive;
    public string DifferText => _differ;
    public string EffectText => _effect;

    public void Start() => Loaded = LoadAsync();

    private async Task LoadAsync()
    {
        if (!_app.Model.Settings.DestinationAvailable) return;
        Stats st;
        try { st = await _app.Model.Compare(Folder); }
        catch (Exception ex)
        {
            _busy = false;
            _status = ex.Message;
            Raise();
            return;
        }
        Show(st);
    }

    private void Show(Stats st)
    {
        _busy = false;
        var onlyComputer = new List<DriveItem>();
        var computerNewer = new List<DriveItem>();
        var driveNewer = new List<DriveItem>();
        foreach (var item in st.PlannedItems)
        {
            if (!item.Newer) onlyComputer.Add(item);
            else if (item.TargetNewer) driveNewer.Add(item);
            else computerNewer.Add(item);
        }
        long onlyComputerCount = st.PlannedCount - st.ReplacedCount, differ = st.ReplacedCount;
        if (st.PlannedCount == 0 && st.ExtraCount == 0)
        {
            _status = st.Errors.Count > 0 ? st.Errors[0] : T.F("Папки одинаковые (файлов: %@). Делать ничего не нужно.", T.Count(st.Unchanged));
            Raise();
            return;
        }
        _status = T.F("Совпадают файлов: %@. Различия (в файлах):", T.Count(st.Unchanged));
        _onlyComputer = T.F("Только на %@: %@", _here, T.Count(onlyComputerCount));
        _onlyDrive = T.F("Только на %@: %@", _drive, T.Count(st.ExtraCount));
        _differ = T.F("Отличаются: %@", T.Count(differ));

        var (accentBg, accentFg) = AppVm.Tone("Accent");
        var (warnBg, warnFg) = AppVm.Tone("Warning");
        var muted = (Brush)System.Windows.Application.Current.FindResource("Brush.TextMuted");
        var rows = new List<ListRowVm>();
        void Group(string name, long count, IEnumerable<ListRowVm> items, int shown)
        {
            if (count == 0) return;
            rows.Add(new ListRowVm { IsHeader = true, Text = name, Detail = T.Count(count) });
            rows.AddRange(items);
            if (shown >= 200)
                rows.Add(new ListRowVm { Glyph = "\uE712", GlyphBrush = muted, Text = T.L("и другие — показаны первые 200") });
        }
        Group(T.F("Только на %@", _here), onlyComputerCount,
            onlyComputer.Select(i => new ListRowVm { Glyph = "\uE7F8", GlyphBrush = muted, Text = i.Path, Value = T.Bytes(i.Size) }), onlyComputer.Count);
        Group(T.F("Только на %@", _drive), st.ExtraCount,
            st.ExtraPaths.Select(p => new ListRowVm { Glyph = p.EndsWith('/') ? "\uE8B7" : "\uEDA2", GlyphBrush = muted, Text = p }), st.ExtraPaths.Count);
        var diff = computerNewer.Concat(driveNewer).ToList();
        Group(T.L("Отличаются"), differ,
            diff.Select(i => new ListRowVm
            {
                Glyph = "\uE8C8",
                GlyphBrush = muted,
                Text = i.Path,
                Tag = T.F("новее на %@", i.TargetNewer ? _drive : _here),
                TagBg = i.TargetNewer ? warnBg : accentBg,
                TagFg = i.TargetNewer ? warnFg : accentFg,
                Value = $"{_here} {T.Bytes(i.Size)} · {_drive} {T.Bytes(i.TargetSize)}",
            }), diff.Count);
        _rows = rows;
        _hasDiff = true;

        // What each button would put in the Trash, said before it is pressed.
        var computerTrash = st.ExtraCount + differ;
        var driveTrash = onlyComputerCount + differ;
        _effect = T.F("«Как на %@»: в корзину на %@ уйдёт файлов: %@. «Как на %@»: в корзину на %@ уйдёт файлов: %@. Из корзины можно вернуть нужное.",
            _here, _drive, T.Count(computerTrash), _drive, _here, T.Count(driveTrash));
        _ready = true;
        Raise();
    }

    public void MakeExact(bool fromDrive)
    {
        _app.Model.MakeExact(Folder, fromDrive);
        Close();
    }
}
