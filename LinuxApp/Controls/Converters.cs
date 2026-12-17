using System.Globalization;
using Avalonia.Data.Converters;
using Material.Icons;

namespace DriveSync.Linux.Controls;

/// <summary>An icon name ("FolderOutline") as a Material icon.</summary>
public sealed class IconConverter : IValueConverter
{
    public static readonly IconConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Enum.TryParse<MaterialIconKind>(value as string, out var kind) ? kind : MaterialIconKind.FolderOutline;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
