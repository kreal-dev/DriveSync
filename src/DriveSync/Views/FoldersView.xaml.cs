using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DriveSync.Core;
using DriveSync.ViewModels;

namespace DriveSync.Views;

public partial class FoldersView : UserControl
{
    public FoldersView() => InitializeComponent();

    private AppVm Vm => (AppVm)DataContext;
    private static FolderVm Row(object sender) => (FolderVm)((FrameworkElement)sender).DataContext;

    public Button NewerButton => ShowNewerButton;

    private void OnChangeDrive(object sender, RoutedEventArgs e) => DriveMenu.Show(Vm, (FrameworkElement)sender);
    private void OnStart(object sender, RoutedEventArgs e) => Vm.ToggleSync();
    private void OnFolderSettings(object sender, RoutedEventArgs e) => Vm.ShowFolderSettings(Row(sender).Folder, (FrameworkElement)sender);
    private void OnAddFolder(object sender, RoutedEventArgs e) => Vm.ChooseFolderToAdd(Window.GetWindow(this));
    private void OnShowNewerAll(object sender, RoutedEventArgs e) => Vm.ShowNewerAll((FrameworkElement)sender);
    private void OnTick(object sender, RoutedEventArgs e) => Vm.SetEnabled(Row(sender), ((CheckBox)sender).IsChecked == true);
    private void OnPull(object sender, RoutedEventArgs e) => Vm.ShowNewer([Row(sender).Folder], (FrameworkElement)sender);
    private void OnSyncFolder(object sender, RoutedEventArgs e) => Vm.SyncFolder(Row(sender));
    private void OnRemove(object sender, RoutedEventArgs e) => Vm.Remove(Row(sender));

    private void OnPill(object sender, MouseButtonEventArgs e)
    {
        var row = Row(sender);
        if (row.PillClickable) Vm.ShowErrors(row.Folder, (FrameworkElement)sender);
    }

    /// <summary>The first folder with files newer on the drive, opened the way a click opens it (screenshots).</summary>
    public bool OpenNewerForCapture()
    {
        var row = Vm.Folders.LastOrDefault(f => f.ShowPull);
        if (row is null) return false;
        Vm.ShowNewer([row.Folder], NewerButton.IsVisible ? NewerButton : this);
        return true;
    }

    /// <summary>The settings button of a folder's row (screenshots anchor the popup there).</summary>
    public FrameworkElement? SettingsButtonOf(Folder folder)
    {
        UpdateLayout();
        return Find(this, folder);
    }

    private static FrameworkElement? Find(DependencyObject parent, Folder folder)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is Button { Tag: "FolderSettings", DataContext: FolderVm row } button && row.Folder == folder) return button;
            if (Find(child, folder) is { } found) return found;
        }
        return null;
    }
}
