using System.Windows;
using System.Windows.Threading;
using DriveSync.Controls;
using DriveSync.Core;
using DriveSync.ViewModels;
using DriveSync.Views;

namespace DriveSync;

public partial class App : Application
{
    private const string MutexName = @"Local\DriveSync.SingleInstance";
    private const string ShowEventName = @"Local\DriveSync.Show";

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private SyncModel? _model;
    private AppVm? _vm;
    private MainWindow? _window;
    private Tray? _tray;

    public static bool Exiting { get; private set; }
    public static bool Capturing { get; private set; }

    public static void Quit() => ((App)Current).Exit_();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(args.Exception.ToString(), "DriveSync", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        var args = e.Args;
        var captureAt = Array.FindIndex(args, a => a.Equals("--capture", StringComparison.OrdinalIgnoreCase));
        Capturing = captureAt >= 0 && captureAt + 1 < args.Length;

        // One copy only: starting it again shows the window of the one that runs.
        if (!Capturing)
        {
            _mutex = new Mutex(true, MutexName, out var first);
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            if (!first)
            {
                _showEvent.Set();
                Exiting = true;
                Shutdown();
                return;
            }
            var waiter = new Thread(() =>
            {
                while (_showEvent.WaitOne()) Dispatcher.BeginInvoke(() => _window?.Reveal());
            }) { IsBackground = true };
            waiter.Start();
        }

        _model = new SyncModel();
        ThemeManager.Apply(_model.Settings.Theme);
        if (Capturing) Motion.Enabled = false;
        _vm = new AppVm(_model);
        _window = new MainWindow(_vm, restoreBounds: !Capturing);
        MainWindow = _window;

        if (Capturing)
        {
            _window.Show();
            _ = Capture.RunAsync(_window, args[captureAt + 1], args);
            return;
        }

        _tray = new Tray(_vm, () => _window.Reveal(), Exit_);
        _model.Start();
        _window.Show();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        Exit_();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Cleanup();
        base.OnExit(e);
    }

    private void Exit_()
    {
        if (Exiting && _window is null) return;
        Exiting = true;
        Cleanup();
        _window?.Close();
        Shutdown();
    }

    private void Cleanup()
    {
        _tray?.Dispose();
        _tray = null;
        _vm?.Dispose();
        _model?.Dispose();
        _model = null;
        _showEvent?.Dispose();
        try { _mutex?.ReleaseMutex(); } catch { /* not the owner */ }
        _mutex?.Dispose();
        _mutex = null;
    }
}
