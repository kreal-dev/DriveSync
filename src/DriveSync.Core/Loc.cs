using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DriveSync.Core;

/// <summary>The interface in two languages. Keys are the Russian text; en.json holds the English, shown unless the
/// system language is Russian (or DRIVESYNC_LANG=ru).</summary>
public static partial class Loc
{
    private static readonly Lazy<Dictionary<string, string>> English = new(Load);

    private static Dictionary<string, string> Load()
    {
        using var stream = typeof(Loc).Assembly.GetManifestResourceStream("DriveSync.Core.Strings.en.json")
            ?? throw new InvalidOperationException("en.json is not embedded");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [];
    }

    /// <summary>All English entries (key = Russian text).</summary>
    public static IReadOnlyDictionary<string, string> Table => English.Value;

    /// <summary>The environment's choice, read on every call: DRIVESYNC_LANG wins, else the UI culture.</summary>
    public static bool IsRussian()
    {
        var forced = Environment.GetEnvironmentVariable("DRIVESYNC_LANG");
        var first = !string.IsNullOrEmpty(forced) ? forced : CultureInfo.CurrentUICulture.Name;
        return first.StartsWith("ru", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Windows and Linux: texts that name the Mac, said of "this computer" instead ([Russian, English]).</summary>
    private static readonly Lazy<Dictionary<string, string[]>> Computer = new(() =>
    {
        using var stream = typeof(Loc).Assembly.GetManifestResourceStream("DriveSync.Core.Strings.pc.json")
            ?? throw new InvalidOperationException("Strings/pc.json is not embedded");
        return JsonSerializer.Deserialize<Dictionary<string, string[]>>(stream) ?? [];
    });

    /// <summary>The Mac's wording is used on macOS only; DRIVESYNC_PLATFORM=pc forces the other (tests).</summary>
    public static bool UsesComputerWording =>
        Environment.GetEnvironmentVariable("DRIVESYNC_PLATFORM") == "pc" || !OperatingSystem.IsMacOS();

    public static string L(string key)
    {
        if (UsesComputerWording && Computer.Value.TryGetValue(key, out var pc)) return IsRussian() ? pc[0] : pc[1];
        return IsRussian() ? key : English.Value.GetValueOrDefault(key, key);
    }

    /// <summary>L(key) with the printf-style holes of the Mac texts (%@ %lld %lu %d %.0f %.1f %%) filled in order.</summary>
    public static string F(string key, params object?[] args) => Format(L(key), args);

    public static string Format(string text, params object?[] args)
    {
        var i = 0;
        return Hole().Replace(text, m =>
        {
            switch (m.Value)
            {
                case "%%": return "%";
                case "%.0f": return Number(args, i++, "F0");
                case "%.1f": return Number(args, i++, "F1");
                default: return i < args.Length ? Convert.ToString(args[i++], CultureInfo.InvariantCulture) ?? "" : "";
            }
        });
    }

    private static string Number(object?[] args, int i, string format) =>
        i < args.Length ? Convert.ToDouble(args[i], CultureInfo.InvariantCulture).ToString(format, CultureInfo.InvariantCulture) : "";

    [GeneratedRegex(@"%(?:%|\.0f|\.1f|@|lld|ld|lu|d)")]
    private static partial Regex Hole();

    /// <summary>"1.5 GB", "12 MB", "300 B" in the interface language.</summary>
    public static string FormatBytes(double bytes)
    {
        string[] units = [L("Б"), L("КБ"), L("МБ"), L("ГБ"), L("ТБ")];
        var i = 0;
        while (bytes >= 1024 && i + 1 < units.Length) { bytes /= 1024; i++; }
        if (i == 0) return $"{bytes.ToString("F0", CultureInfo.InvariantCulture)} {units[i]}";
        return $"{bytes.ToString(bytes < 10 ? "F1" : "F0", CultureInfo.InvariantCulture)} {units[i]}";
    }

    /// <summary>The home folder shown as "~".</summary>
    public static string Abbreviate(string path)
    {
        var home = SyncModel.HomeFolder;
        if (string.IsNullOrEmpty(home)) return path;
        if (path == home) return "~";
        foreach (var sep in new[] { '/', '\\' })
            if (path.StartsWith(home + sep, StringComparison.Ordinal)) return "~" + path[home.Length..];
        return path;
    }
}
