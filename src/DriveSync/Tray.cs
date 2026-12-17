using DriveSync.ViewModels;
using WinForms = System.Windows.Forms;

namespace DriveSync;

/// <summary>The tray icon: a status line and Sync Now / Stop, Open DriveSync, Quit. Disposed on exit, or Windows keeps a ghost icon.</summary>
public sealed class Tray : IDisposable
{
    private readonly AppVm _vm;
    private readonly WinForms.NotifyIcon _icon;
    private readonly WinForms.ContextMenuStrip _menu = new();
    private readonly WinForms.ToolStripMenuItem _status = new() { Enabled = false };
    private readonly WinForms.ToolStripMenuItem _sync = new();

    public Tray(AppVm vm, Action show, Action quit)
    {
        _vm = vm;
        var open = new WinForms.ToolStripMenuItem(T.L("Открыть DriveSync"));
        open.Font = new System.Drawing.Font(open.Font, System.Drawing.FontStyle.Bold);
        open.Click += (_, _) => show();
        _sync.Click += (_, _) => _vm.ToggleSync();
        var exit = new WinForms.ToolStripMenuItem(T.L("Выйти"));
        exit.Click += (_, _) => quit();
        _menu.Items.AddRange([_status, new WinForms.ToolStripSeparator(), _sync, open, new WinForms.ToolStripSeparator(), exit]);

        _icon = new WinForms.NotifyIcon
        {
            Icon = Environment.ProcessPath is { } exe ? System.Drawing.Icon.ExtractAssociatedIcon(exe) ?? System.Drawing.SystemIcons.Application : System.Drawing.SystemIcons.Application,
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) => { if (e.Button == WinForms.MouseButtons.Left) show(); };
        vm.Refreshed += Update;
        Update();
    }

    private void Update()
    {
        var text = _vm.StatusTitle.Length > 0 ? _vm.StatusTitle : "DriveSync";
        _status.Text = text;
        _icon.Text = text.Length > 63 ? text[..63] : text;
        _sync.Text = _vm.IsRunning ? T.L("Остановить") : T.L("Синхронизировать сейчас");
        _sync.Enabled = _vm.SyncEnabled;
    }

    public void Dispose()
    {
        _vm.Refreshed -= Update;
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
    }
}
