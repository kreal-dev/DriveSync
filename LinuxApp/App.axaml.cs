using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using DriveSync.Core;
using DriveSync.Linux.Controls;
using DriveSync.Linux.Services;
using DriveSync.Linux.ViewModels;
using DriveSync.Linux.Views;

namespace DriveSync.Linux;

public sealed class App : Application
{
    private SingleInstance? _single;
    private TrayIcon? _tray;
    private SyncModel? _model;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // The app lives in the tray: closing the window does not end it. Quit does.
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var capturing = Program.CaptureFolder != null;
            if (!capturing)
            {
                _single = new SingleInstance();
                if (!_single.IsFirst)
                {
                    _single.AskFirstToShow();
                    desktop.Shutdown();
                    return;
                }
            }

            _model = new SyncModel();   // made on the UI thread: its events come back here
            ThemeManager.Attach(this);
            ThemeManager.Apply(_model.Settings.Theme);
            var vm = new MainViewModel(_model);
            var window = new MainWindow { DataContext = vm, HideOnClose = !capturing };
            if (capturing)
            {
                window.Width = 1240;
                window.Height = 820;
                window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
            else window.UseSavedPlacement(WindowPlacement.Load());

            // A mirror about to remove most of a copy asks first: a source that went away looks the same as one emptied on purpose.
            var model = _model;
            if (!capturing)
                model.MassTrashHeld += (folder, stats) => Dispatcher.UIThread.Post(async () =>
                {
                    var (title, text, confirm) = model.MassTrashQuestion(folder, stats);
                    window.ShowAndRaise();
                    if (await Dialogs.Confirm(window, title, text, confirm, Str.L("Оставить как есть"))) model.TrashHeldExtras(folder);
                });
            _model.Start();
            if (!capturing)
            {
                _single!.Listen(() => Dispatcher.UIThread.Post(window.ShowAndRaise));
                BuildTray(window, desktop);
                if (!Program.StartHidden) window.Show();
            }
            else
            {
                window.Show();
                _ = Capture.RunAsync(window, vm, Program.CaptureFolder!, desktop);
            }
            desktop.Exit += (_, _) =>
            {
                _tray?.Dispose();
                _model?.Dispose();
                _single?.Dispose();
            };
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>The tray icon: Sync now, Stop, Open DriveSync, Quit. Their state follows the model.</summary>
    private void BuildTray(MainWindow window, IClassicDesktopStyleApplicationLifetime desktop)
    {
        var model = _model!;
        var syncNow = new NativeMenuItem(Str.L("Синхронизировать сейчас"));
        var stop = new NativeMenuItem(Str.L("Остановить"));
        var open = new NativeMenuItem(Str.L("Открыть DriveSync"));
        var quit = new NativeMenuItem(Str.L("Завершить DriveSync"));
        syncNow.Click += (_, _) => model.SyncAll();
        stop.Click += (_, _) => model.Stop();
        open.Click += (_, _) => window.ShowAndRaise();
        quit.Click += (_, _) =>
        {
            window.Quitting = true;
            window.Close();
            desktop.Shutdown();
        };
        void UpdateItems()
        {
            syncNow.IsEnabled = !model.Running && model.Settings.DestinationAvailable;
            stop.IsEnabled = model.Running;
        }
        model.Changed += () => Dispatcher.UIThread.Post(UpdateItems);
        UpdateItems();
        using var icon = AssetLoader.Open(new Uri("avares://DriveSync/Assets/icon.png"));
        _tray = new TrayIcon
        {
            Icon = new WindowIcon(icon),
            ToolTipText = "DriveSync",
            Menu = new NativeMenu { syncNow, stop, new NativeMenuItemSeparator(), open, quit },
            IsVisible = true,
        };
        _tray.Clicked += (_, _) => window.ShowAndRaise();
    }
}
