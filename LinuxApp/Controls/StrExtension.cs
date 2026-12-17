using Avalonia.Markup.Xaml;
using DriveSync.Linux.Services;

namespace DriveSync.Linux.Controls;

/// <summary>XAML: <c>Text="{c:Str Папки}"</c> — the text through Str (the core's Loc with the Linux wording over it).</summary>
public sealed class StrExtension : MarkupExtension
{
    public StrExtension() { }

    public StrExtension(string key) => Key = key;

    public string Key { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => Str.L(Key);
}
