using System.Windows;
using DriveSync.Controls;
using DriveSync.ViewModels;

namespace DriveSync.Views;

/// <summary>"Compare — name": modal over the main window, in the app's theme. Never taller than the screen's work area.</summary>
public partial class CompareWindow : Window
{
    private readonly CompareVm _vm;

    public CompareVm Vm => _vm;
    public FrameworkElement Surface => Root;

    public CompareWindow(Window owner, CompareVm vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        Owner = owner;
        vm.Close = Close;
        var area = SystemParameters.WorkArea;
        MaxHeight = area.Height;
        ListScroll.MaxHeight = Math.Max(120, Math.Min(320, area.Height - 380));
        SourceInitialized += (_, _) => WindowBackdrop.Apply(this, ThemeManager.IsDark, false);
        vm.Start();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
    private void OnLikeDrive(object sender, RoutedEventArgs e) => _vm.MakeExact(true);
    private void OnLikeComputer(object sender, RoutedEventArgs e) => _vm.MakeExact(false);
}
