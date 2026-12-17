using System.Windows;
using System.Windows.Controls;
using DriveSync.ViewModels;

namespace DriveSync.Views;

public partial class ListPopupContent : UserControl
{
    public ListPopupContent() => InitializeComponent();

    private void OnRowButton(object sender, RoutedEventArgs e) => ((ListRowVm)((FrameworkElement)sender).DataContext).ButtonAction?.Invoke();
    private void OnButton(object sender, RoutedEventArgs e) => ((ListButtonVm)((FrameworkElement)sender).DataContext).Action();
}
