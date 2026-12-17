using System.Windows;
using System.Windows.Controls;
using DriveSync.ViewModels;

namespace DriveSync.Views;

public partial class SettingsView : UserControl
{
    public SettingsView() => InitializeComponent();
    private AppVm Vm => (AppVm)DataContext;
    private void OnChangeDrive(object sender, RoutedEventArgs e) => DriveMenu.Show(Vm, (FrameworkElement)sender);
    private void OnChangeSource(object sender, RoutedEventArgs e) => Vm.ChooseSourceRoot(Window.GetWindow(this));
    private void OnHomeSource(object sender, RoutedEventArgs e) => Vm.UseHomeAsSource();
    private void OnExport(object sender, RoutedEventArgs e) => Vm.ExportSettings(Window.GetWindow(this));
    private void OnImport(object sender, RoutedEventArgs e) => Vm.ImportSettings(Window.GetWindow(this));
    private void OnShowFile(object sender, RoutedEventArgs e) => AppVm.ShowSettingsFile();
    private void OnExcludedCommit(object sender, RoutedEventArgs e) => Vm.ExcludedText = ((TextBox)sender).Text;

    private void OnExcludedKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter) System.Windows.Input.Keyboard.ClearFocus();
    }

    private void OnTheme(object sender, RoutedEventArgs e) => Vm.SetTheme((string)((FrameworkElement)sender).Tag);
}
