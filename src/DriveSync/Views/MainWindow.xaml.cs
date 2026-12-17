using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DriveSync.Controls;
using DriveSync.Core;
using DriveSync.ViewModels;

namespace DriveSync.Views;

public partial class MainWindow : Window
{
    private readonly AppVm _vm;
    private readonly UIElement[] _views;
    private readonly RadioButton[] _nav;
    private readonly FoldersView _folders = new();
    private Popup? _popup;
    private bool _navigating;
    private int _page = -1;

    public FoldersView FoldersPage => _folders;
    public AppVm Vm => _vm;
    public Popup? OpenPopup => _popup is { IsOpen: true } ? _popup : null;

    /// <summary>Screenshots: popups stay open although the window, started by a script, may not be active.</summary>
    public static bool Capturing { get; set; }

    public MainWindow(AppVm vm, bool restoreBounds)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        WindowStore.Apply(this, restoreBounds);
        _views = [_folders, new LogView(), new SettingsView()];
        _nav = [NavFolders, NavLog, NavSettings];
        vm.ListRequested += OpenList;
        vm.PageRequested += ShowPage;
        vm.FolderSettingsRequested += OpenFolderSettings;
        vm.CompareRequested += OpenCompare;
        SourceInitialized += (_, _) => { WindowBackdrop.HideSystemCaptionButtons(this); ApplyBackdrop(); };
        StateChanged += (_, _) => UpdateMaximizedLayout();
        Loaded += OnLoaded;
        PreviewKeyDown += OnPreviewKeyDown;
        Closing += OnClosing;
        ThemeManager.Changed += () => { ApplyBackdrop(); MoveNavIndicator(false); };
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Drift(Blob1T, 70, 40, 26);
        Drift(Blob2T, -60, 50, 31);
        Drift(Blob3T, 40, -60, 37);
        UpdateMaximizedLayout();
        ShowPage(_vm.CurrentPage);
        MoveNavIndicator(false);
    }

    private static void Drift(TranslateTransform t, double dx, double dy, int seconds)
    {
        if (!Motion.Enabled) return;
        var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
        t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, dx, TimeSpan.FromSeconds(seconds)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease });
        t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, dy, TimeSpan.FromSeconds(seconds * 1.3)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease });
    }

    // ───────────── navigation ─────────────

    public void ShowPage(int page)
    {
        page = Math.Clamp(page, 0, _views.Length - 1);
        _navigating = true;
        _nav[page].IsChecked = true;
        _navigating = false;
        var forward = page >= _page;
        _page = page;
        _vm.CurrentPage = page;
        Pages.Navigate(_views[page], forward);
        MoveNavIndicator(true);
    }

    private void OnNavChecked(object sender, RoutedEventArgs e)
    {
        if (_navigating) return;
        ShowPage(Array.IndexOf(_nav, (RadioButton)sender));
    }

    private void MoveNavIndicator(bool animate)
    {
        var radio = _nav[Math.Max(_page, 0)];
        if (!radio.IsLoaded) return;
        var y = radio.TranslatePoint(new Point(0, 0), NavGrid).Y;
        if (!animate || !Motion.Enabled)
        {
            NavIndicatorT.BeginAnimation(TranslateTransform.YProperty, null);
            NavIndicatorT.Y = y;
            return;
        }
        NavIndicatorT.BeginAnimation(TranslateTransform.YProperty, Motion.Double(null, y, 420, Motion.Spring));
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        if (ctrl && e.Key is Key.D1 or Key.D2 or Key.D3) ShowPage(e.Key - Key.D1);
        else if (ctrl && e.Key == Key.O) _vm.ChooseFolderToAdd(this);
        else if (ctrl && e.Key == Key.S && !_vm.IsRunning && _vm.SyncEnabled) _vm.ToggleSync();
        else if (e.Key == Key.Escape && _popup is not { IsOpen: true } && _vm.IsRunning) _vm.ToggleSync();
        else return;
        e.Handled = true;
    }

    // ───────────── chrome ─────────────

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnClose(object sender, RoutedEventArgs e) => Close();
    private void OnToggleTheme(object sender, RoutedEventArgs e) => _vm.ToggleTheme();
    private void OnSync(object sender, RoutedEventArgs e) => _vm.ToggleSync();

    private void UpdateMaximizedLayout()
    {
        // With a custom chrome a maximized window overshoots the screen by the resize border.
        Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
        MaxButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
    }

    private void ApplyBackdrop() => WindowBackdrop.Apply(this, ThemeManager.IsDark, false);

    /// <summary>Closing the window hides it: the app keeps working from the tray. Only Quit ends it.</summary>
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!App.Capturing) WindowStore.Save(this);
        if (App.Exiting) return;
        e.Cancel = true;
        _popup?.SetCurrentValue(Popup.IsOpenProperty, false);
        Hide();
    }

    public void Reveal()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
    }

    // ───────────── the popup list ─────────────

    private void OpenList(ListVm list, FrameworkElement anchor)
    {
        if (_popup is not null) _popup.IsOpen = false;
        var popup = new Popup
        {
            PlacementTarget = anchor,
            Placement = PlacementMode.Bottom,
            StaysOpen = !Capturing,
            AllowsTransparency = true,
            PopupAnimation = PopupAnimation.Fade,
            Child = new ListPopupContent { DataContext = list },
        };
        list.Close = () => popup.IsOpen = false;
        _popup = popup;
        popup.IsOpen = true;
    }

    // ───────────── folder settings (popup) and compare (modal window) ─────────────

    private void OpenFolderSettings(Folder folder, FrameworkElement anchor)
    {
        if (_popup is not null) _popup.IsOpen = false;
        if (!anchor.IsLoaded) anchor = _folders;
        var vm = new FolderSettingsVm(_vm, folder);
        var content = new FolderSettingsContent { DataContext = vm };
        var popup = new Popup
        {
            PlacementTarget = anchor,
            Placement = PlacementMode.Bottom,
            HorizontalOffset = Math.Min(0, anchor.ActualWidth - 528),  // opens under its button, growing to the left
            StaysOpen = !Capturing,
            AllowsTransparency = true,
            PopupAnimation = PopupAnimation.Fade,
            Child = content,
        };
        vm.Close = () => popup.IsOpen = false;
        vm.Reopen = () => OpenFolderSettings(folder, anchor);
        _popup = popup;
        Action update = vm.Update;
        _vm.Refreshed += update;   // the names follow a changed drive
        popup.Closed += (_, _) => _vm.Refreshed -= update;
        popup.IsOpen = true;
    }

    /// <summary>One modal window at a time: the popup is closed first, then the window opens over this one.</summary>
    private void OpenCompare(Folder folder)
    {
        _popup?.SetCurrentValue(Popup.IsOpenProperty, false);
        Dispatcher.BeginInvoke(() => CreateCompare(folder).ShowDialog());
    }

    public CompareWindow CreateCompare(Folder folder) => new(this, new CompareVm(_vm, folder));

    /// <summary>The folder's settings popup, opened under its gear (screenshots).</summary>
    public void OpenFolderSettingsForCapture(Folder folder)
    {
        ShowPage(0);
        OpenFolderSettings(folder, _folders.SettingsButtonOf(folder) ?? _folders);
    }
}
