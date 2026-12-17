using System.Reflection;
using System.Text.Json;
using System.Windows.Markup;
using DriveSync.Core;

namespace DriveSync;

/// <summary>The interface texts: Windows wording (computer, Recycle Bin, File Explorer, tray) laid over Loc of the core.
/// Keys are the Russian text, as in the core; Strings/ru.json and en.json only hold what differs on Windows.</summary>
public static class T
{
    private static readonly Lazy<Dictionary<string, string>> Ru = new(() => Load("ru"));
    private static readonly Lazy<Dictionary<string, string>> En = new(() => Load("en"));

    private static Dictionary<string, string> Load(string name)
    {
        using var stream = typeof(T).Assembly.GetManifestResourceStream($"DriveSync.Strings.{name}.json");
        return stream is null ? [] : JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [];
    }

    public static string L(string key)
    {
        var overlay = Loc.IsRussian() ? Ru.Value : En.Value;
        return overlay.TryGetValue(key, out var text) ? text : Loc.L(key);
    }

    public static string F(string key, params object?[] args) => Loc.Format(L(key), args);

    public static string Bytes(double bytes) => Loc.FormatBytes(bytes);

    public static string Count(long n) => n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

    public static string When(DateTime date)
    {
        var culture = System.Globalization.CultureInfo.GetCultureInfo(Loc.IsRussian() ? "ru-RU" : "en-US");
        var today = DateTime.Today;
        var format = date.Date == today ? L("'сегодня' HH:mm") : date.Date == today.AddDays(-1) ? L("'вчера' HH:mm") : "d MMM HH:mm";
        return date.ToString(format, culture);
    }
}

/// <summary>{l:T 'Папки'} in XAML.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension(string key) : MarkupExtension
{
    public string Key { get; set; } = key;
    public override object ProvideValue(IServiceProvider serviceProvider) => T.L(Key);
}
