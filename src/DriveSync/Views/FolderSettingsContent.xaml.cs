using System.Windows;
using System.Windows.Controls;
using DriveSync.ViewModels;

namespace DriveSync.Views;

public partial class FolderSettingsContent : UserControl
{
    public FolderSettingsContent() => InitializeComponent();

    private FolderSettingsVm Vm => (FolderSettingsVm)DataContext;

    private void OnChange(object sender, RoutedEventArgs e) => Vm.PickDestination();
    private void OnDefault(object sender, RoutedEventArgs e) => Vm.UseDefault();
    private void OnCompare(object sender, RoutedEventArgs e) => Vm.Compare();
    private void OnCancelMirror(object sender, RoutedEventArgs e) => Vm.CancelMirror();
    private void OnEnableMirror(object sender, RoutedEventArgs e) => Vm.EnableMirror();
}
