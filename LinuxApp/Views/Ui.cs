using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DriveSync.Linux.Controls;
using Material.Icons;
using Material.Icons.Avalonia;

namespace DriveSync.Linux.Views;

/// <summary>Small builders shared by the flyouts and dialogs made in code: icons, buttons, pills and captions in the theme's brushes.</summary>
public static class Ui
{
    public static MaterialIcon Icon(MaterialIconKind kind, string brush = "Brush.TextMuted", double size = 15)
    {
        var icon = new MaterialIcon { Kind = kind, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        icon.Bind(TemplatedControl.ForegroundProperty, icon.GetResourceObservable(brush));
        return icon;
    }

    public static Button Button(string text, bool primary, Action click, MaterialIconKind? icon = null)
    {
        var button = new Button { VerticalAlignment = VerticalAlignment.Center };
        if (icon is { } kind)
            button.Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6,
                Children = { new MaterialIcon { Kind = kind, Width = 14, Height = 14 }, new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center } },
            };
        else button.Content = text;
        button.Classes.Add(primary ? "primary" : "ghost");
        button.Classes.Add("small");
        button.Click += (_, _) => click();
        return button;
    }

    public static Button Chip(string text, Action click)
    {
        var chip = new Button { Content = text };
        chip.Classes.Add("chip");
        chip.Click += (_, _) => click();
        return chip;
    }

    public static TextBlock Text(string text, string cls = "caption", bool wrap = true) => new()
    {
        Text = text, Classes = { cls }, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
    };

    public static TextBlock Section(string text)
    {
        var block = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeight.SemiBold };
        block.Bind(TextBlock.ForegroundProperty, block.GetResourceObservable("Brush.TextMuted"));
        return block;
    }

    /// <summary>A tag in the pill style: icon and word (a value is never shown by colour alone). tone: accent, success, warning, danger or "".</summary>
    public static Border Pill(string text, MaterialIconKind icon, string tone)
    {
        var pill = new Border { Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new MaterialIcon { Kind = icon }, new TextBlock { Text = text } } } };
        pill.Classes.Add("pill");
        if (tone.Length > 0) pill.Classes.Add(tone);
        return pill;
    }

    public static RingArc Spinner()
    {
        var ring = new RingArc { Width = 14, Height = 14, StrokeThickness = 2, IsSpinning = true, VerticalAlignment = VerticalAlignment.Center };
        ring.Bind(RingArc.StrokeProperty, ring.GetResourceObservable("Brush.Accent"));
        return ring;
    }
}

/// <summary>A small window that blocks its owner: Return takes <see cref="Default"/>, Escape closes it with false.</summary>
public class ModalWindow : Window
{
    public Action? Default { get; set; }

    public ModalWindow(string title, double width)
    {
        Title = title;
        Width = width;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = Application.Current?.FindResource("Font.Body") as FontFamily ?? FontFamily;
        this.Bind(BackgroundProperty, this.GetResourceObservable("Brush.CardSolid"));
        this.Bind(ForegroundProperty, this.GetResourceObservable("Brush.Text"));
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Close(false); }
            else if (e.Key == Key.Enter && Default != null) { e.Handled = true; Default(); }
        };
    }

    /// <summary>No taller than the owner's screen allows.</summary>
    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (Screens.ScreenFromWindow(this) is { } screen) MaxHeight = screen.WorkingArea.Height / screen.Scaling * 0.95;
    }
}

/// <summary>The two questions the app asks: a notice with one button, and a confirmation that names its action.</summary>
public static class Dialogs
{
    public static Task Alert(Window owner, string title, string text) => Ask(owner, title, text, "OK", null);

    /// <summary>The confirm button names the action ("Replace"), never "Yes"; Return confirms, Escape cancels.</summary>
    public static async Task<bool> Confirm(Window owner, string title, string text, string confirm, string cancel) =>
        await Ask(owner, title, text, confirm, cancel);

    private static async Task<bool> Ask(Window owner, string title, string text, string confirm, string? cancel)
    {
        var window = new ModalWindow(title, 440);
        var heading = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap };
        heading.Classes.Add("h2");
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        if (cancel != null) bar.Children.Add(Ui.Button(cancel, false, () => window.Close(false)));
        bar.Children.Add(Ui.Button(confirm, true, () => window.Close(true)));
        window.Default = () => window.Close(true);
        window.Content = new StackPanel
        {
            Margin = new Thickness(24, 22, 24, 20), Spacing = 10,
            Children = { heading, new TextBlock { Text = text, Classes = { "muted" }, TextWrapping = TextWrapping.Wrap }, new Border { Height = 6 }, bar },
        };
        return await window.ShowDialog<bool>(owner);
    }
}
