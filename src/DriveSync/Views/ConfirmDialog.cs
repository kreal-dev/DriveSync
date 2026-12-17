using System.Windows;
using System.Windows.Controls;
using DriveSync.Controls;

namespace DriveSync.Views;

/// <summary>A question that names its action: Return confirms, Escape cancels. The confirm button repeats the action ("Replace"), not "Yes".</summary>
public sealed class ConfirmDialog : Window
{
    private ConfirmDialog(Window? owner, string title, string text, string confirm)
    {
        Title = title;
        Owner = owner;
        WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Brush.Bg");
        SetResourceReference(ForegroundProperty, "Brush.Text");
        SetResourceReference(FontFamilyProperty, "Font.Body");

        var heading = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap };
        heading.SetResourceReference(FrameworkElement.StyleProperty, "H2");
        var body = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(0, 10, 0, 0) };
        body.SetResourceReference(FrameworkElement.StyleProperty, "Muted");

        var cancel = new Button { Content = T.L("Отмена"), IsCancel = true, Padding = new Thickness(14, 8, 14, 8), FontSize = 12.5 };
        cancel.SetResourceReference(FrameworkElement.StyleProperty, "GhostButton");
        var ok = new Button { Content = confirm, IsDefault = true, Padding = new Thickness(14, 8, 14, 8), FontSize = 12.5, Margin = new Thickness(8, 0, 0, 0) };
        ok.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButton");
        ok.Click += (_, _) => DialogResult = true;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);

        var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 20) };
        panel.Children.Add(heading);
        panel.Children.Add(body);
        panel.Children.Add(buttons);
        Content = panel;
        SourceInitialized += (_, _) => WindowBackdrop.Apply(this, ThemeManager.IsDark, false);
    }

    public static bool Ask(Window? owner, string title, string text, string confirm) => new ConfirmDialog(owner, title, text, confirm).ShowDialog() == true;
}
