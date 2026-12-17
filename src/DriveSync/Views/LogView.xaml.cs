using System.Windows;
using System.Windows.Controls;
using DriveSync.ViewModels;

namespace DriveSync.Views;

public partial class LogView : UserControl
{
    public LogView() => InitializeComponent();
    private void OnClear(object sender, RoutedEventArgs e) => ((AppVm)DataContext).ClearLog();
}
