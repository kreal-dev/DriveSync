using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using DriveSync.Linux.ViewModels;

namespace DriveSync.Linux.Views;

public sealed partial class FolderRow : UserControl
{
    public FolderRow() => AvaloniaXamlLoader.Load(this);

    private FolderRowViewModel? Row => DataContext as FolderRowViewModel;

    private void OnPullClick(object? sender, RoutedEventArgs e)
    {
        if (Row is { } row && this.FindControl<Button>("PullButton") is { } anchor)
            ListFlyouts.ShowNewer(anchor, row.Model, [row.Folder]);
    }

    private void OnPillPressed(object? sender, PointerPressedEventArgs e)
    {
        if (Row is { PillClickable: true } row && this.FindControl<Border>("Pill") is { } anchor)
            ListFlyouts.ShowErrors(anchor, row.Model, row.Folder);
    }

    private void OnSettingsClick(object? sender, RoutedEventArgs e)
    {
        if (Row is { } row && sender is Control anchor && TopLevel.GetTopLevel(this) is MainWindow host)
            FolderSettingsFlyout.Show(anchor, host, row.Model, row.Folder);
    }

    private void OnSyncClick(object? sender, RoutedEventArgs e) => Row?.SyncNow();

    private void OnRemoveClick(object? sender, RoutedEventArgs e) => Row?.Remove();
}
