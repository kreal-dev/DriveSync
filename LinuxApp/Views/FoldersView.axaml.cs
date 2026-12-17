using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using DriveSync.Linux.ViewModels;

namespace DriveSync.Linux.Views;

public sealed partial class FoldersView : UserControl
{
    public FoldersView() => AvaloniaXamlLoader.Load(this);

    private MainWindow? Host => TopLevel.GetTopLevel(this) as MainWindow;

    private void OnChangeDrive(object? sender, RoutedEventArgs e) { if (sender is Control anchor) Host?.ShowDriveMenu(anchor); }

    private void OnAddFolder(object? sender, RoutedEventArgs e) => Host?.ChooseFolderToAdd();

    private void OnShowFiles(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm && sender is Control anchor)
        {
            var folders = vm.Model.Settings.Folders.Where(f => f.Enabled && f.DriveNewerCount > 0).ToList();
            ListFlyouts.ShowNewer(anchor, vm.Model, folders);
        }
    }
}
