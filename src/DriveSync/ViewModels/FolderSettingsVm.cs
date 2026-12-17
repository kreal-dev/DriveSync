using System.Windows;
using DriveSync.Core;

namespace DriveSync.ViewModels;

/// <summary>The popup "Folder Settings — name": where the folder lands on the drive, and Add or Mirror. Turning the mirror on first counts
/// what it would send to the Trash and asks; every decision is the SyncModel's.</summary>
public sealed class FolderSettingsVm : Bindable
{
    private readonly AppVm _app;
    private int _pending;   // the mode being confirmed: 1 this computer → drive, 2 drive → this computer
    private bool _busy, _canEnable;
    private string _confirmText = "", _confirmList = "";

    public Folder Folder { get; }
    /// <summary>Set by the window that shows the popup.</summary>
    public Action Close { get; set; } = () => { };
    /// <summary>Shows the popup again (after a dialog that had to close it).</summary>
    public Action Reopen { get; set; } = () => { };

    public FolderSettingsVm(AppVm app, Folder folder)
    {
        _app = app;
        Folder = folder;
    }

    private SyncModel Model => _app.Model;
    private static Window? Owner => Application.Current.MainWindow;

    public string Heading => T.F("Настройки папки — %@", FolderVm.TitleOf(Folder));
    public string WhereLabel => T.L("Куда");
    public bool DriveThere => Model.Settings.DestinationAvailable;
    public string DestinationText => Model.Settings.DestinationRoot.Length > 0 ? Loc.Abbreviate(Model.Settings.DestinationFor(Folder)) : T.L("Диск не выбран");
    public string WhereNote => Model.Settings.DestinationRoot.Length > 0
        ? T.F("Папка на диске %@, куда копировать «%@». Её содержимое не трогается, пока не включено зеркало.", _app.DriveLabel(), FolderVm.TitleOf(Folder))
        : T.L("Подключите диск, чтобы выбрать на нём папку.");
    public bool CanUseDefault => Folder.Destination.Length > 0;

    private string Here => Model.SourceVolume(Folder);
    private string Drive => Model.DriveVolume;
    private int CurrentMode => !Folder.Mirror ? 0 : Folder.MirrorFromDrive ? 2 : 1;
    /// <summary>The mode shown: the one being confirmed, else the folder's own.</summary>
    private int Mode => _pending > 0 ? _pending : CurrentMode;

    public bool AddChecked { get => Mode == 0; set { if (value) _ = ChooseAsync(0); } }
    public bool MirrorChecked { get => Mode == 1; set { if (value) _ = ChooseAsync(1); } }
    public bool MirrorBackChecked { get => Mode == 2; set { if (value) _ = ChooseAsync(2); } }
    public string AddText => T.L("Добавлять");
    public string MirrorText => T.F("Зеркало: %@ → %@", Here, Drive);
    public string MirrorTip => T.F("Работаете на %@, %@ повторяет его", Here, Drive);
    public string MirrorBackText => T.F("Зеркало: %@ → %@", Drive, Here);
    public string MirrorBackTip => T.F("Работаете на %@, %@ повторяет его", Drive, Here);
    public string CompareTip => T.F("Показать, чем папка на %@ и на %@ отличаются, и сделать одну точной копией другой", Here, Drive);
    public string ModeNote => Mode == 0
        ? T.F("Добавлять: новые и изменённые файлы копируются с %@ на %@. На %@ ничего не удаляется, более новые файлы там не трогаются.", Here, Drive, Drive)
        : Mode == 1
            ? T.F("Зеркало %@ → %@: работаете в папке на %@, а на %@ она становится такой же — новое и изменённое копируется, удалённое уходит в корзину на %@. С %@ на %@ ничего не копируется.", Here, Drive, Here, Drive, Drive, Drive, Here)
            : T.F("Зеркало %@ → %@: работаете в папке на %@, а на %@ она становится такой же — новое и изменённое копируется, удалённое уходит в корзину на %@. С %@ на %@ ничего не копируется.", Drive, Here, Drive, Here, Here, Here, Drive);

    /// <summary>Re-reads every name: the drive or the folder's volume may have changed since the popup opened.</summary>
    public void Update() => Raise();

    public bool ConfirmVisible => _pending > 0;
    public bool Busy => _busy;
    public string ConfirmText => _confirmText;
    public string ConfirmList => _confirmList;
    public bool HasConfirmList => _confirmList.Length > 0;
    public bool CanEnable => _canEnable;

    // ───────────── where ─────────────

    public void PickDestination()
    {
        Close();
        _app.ChooseFolderDestination(Owner, Folder);
        Reopen();
    }

    public void UseDefault()
    {
        Model.SetFolderDestination(Folder, null);
        Raise();
    }

    public void Compare()
    {
        Close();
        _app.OpenCompare(Folder);
    }

    // ───────────── mode ─────────────

    private async Task ChooseAsync(int mode)
    {
        if (mode == CurrentMode) { CancelMirror(); return; }
        if (mode == _pending) return;
        if (mode == 0)
        {
            _pending = 0;
            _busy = false;
            Model.SetFolderMirror(Folder, false);
            Raise();
            return;
        }
        await ConfirmAsync(mode);
    }

    /// <summary>Before a mirror removes anything: what would go, counted on the side that becomes the copy.</summary>
    private async Task ConfirmAsync(int mode)
    {
        var back = mode == 2;
        var target = back ? Here : Drive;
        _pending = mode;
        _canEnable = false;
        _confirmList = "";
        if (!DriveThere)
        {
            _busy = false;
            _confirmText = T.F("Подключите диск: сначала посмотрю, что уйдёт в корзину на %@.", target);
            Raise();
            return;
        }
        _busy = true;
        _confirmText = T.F("Смотрю, что уйдёт в корзину на %@…", target);
        Raise();
        Stats stats;
        try { stats = await Model.PreviewMirror(Folder, back); }
        catch (Exception ex)
        {
            if (_pending != mode) return;
            _busy = false;
            _confirmText = ex.Message;
            Raise();
            return;
        }
        if (_pending != mode) return;  // cancelled or switched while counting
        _busy = false;
        _canEnable = true;
        if (stats.ExtraCount == 0 && stats.ReplacedCount == 0)
            _confirmText = T.F("На %@ нет лишнего: включение ничего не уберёт.", target);
        else
        {
            var extra = T.Count(stats.ExtraCount);
            var bytes = T.Bytes(stats.ExtraBytes);
            var replaced = T.Count(stats.ReplacedCount);
            _confirmText = stats.ReplacedCount == 0 ? T.F("В корзину на %@ уйдёт лишнее: %@ (%@).", target, extra, bytes)
                : stats.ExtraCount == 0 ? T.F("В корзину на %@ уйдут версии, которые заменятся: %@.", target, replaced)
                : T.F("В корзину на %@ уйдёт: лишнего — %@ (%@), версий, которые заменятся, — %@.", target, extra, bytes, replaced);
            var first = stats.ExtraPaths.Take(8).ToList();
            var list = string.Join("\n", first);
            if (stats.ExtraPaths.Count > first.Count) list += "\n" + T.F("и ещё %@", T.Count(stats.ExtraPaths.Count - first.Count));
            _confirmList = list;
        }
        if (stats.Errors.Count > 0) _confirmText += "\n" + stats.Errors[0];
        Raise();
    }

    public void CancelMirror()
    {
        _pending = 0;
        _busy = false;
        Raise();
    }

    public void EnableMirror()
    {
        if (_pending == 0 || !_canEnable) return;
        var fromDrive = _pending == 2;
        _pending = 0;
        _canEnable = false;
        Model.SetFolderMirror(Folder, true, fromDrive);
        Raise();
    }
}
