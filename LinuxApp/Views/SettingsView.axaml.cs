using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using DriveSync.Linux.ViewModels;

namespace DriveSync.Linux.Views;

public sealed partial class SettingsView : UserControl
{
    public SettingsView() => AvaloniaXamlLoader.Load(this);

    private MainWindow? Host => TopLevel.GetTopLevel(this) as MainWindow;

    private void OnChangeDrive(object? sender, RoutedEventArgs e) { if (sender is Control anchor) Host?.ShowDriveMenu(anchor); }

    private void OnChangeSource(object? sender, RoutedEventArgs e) => Host?.ChooseSourceRoot();

    private void OnSourceHome(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm) vm.Model.SetSourceRoot(DriveSync.Core.SyncModel.HomeFolder);
    }

    private void OnExport(object? sender, RoutedEventArgs e) => Host?.ExportSettings();

    private void OnImport(object? sender, RoutedEventArgs e) => Host?.ImportSettings();

    private void OnReveal(object? sender, RoutedEventArgs e) => Host?.RevealSettingsFile();

    private void Commit()
    {
        if (DataContext is MainViewModel vm && this.FindControl<TextBox>("Excluded") is { } box) vm.CommitExcluded(box.Text ?? "");
    }

    private void OnExcludedLeft(object? sender, RoutedEventArgs e) => Commit();

    private void OnExcludedKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Commit();
    }
}
