using System.Reflection;
using System.Text.Json;
using DriveSync.Core;

namespace DriveSync.Linux.Services;

/// <summary>Texts: the core's Loc, with the Linux wording (Strings/ru.json, en.json, keyed by the Russian text) laid over it.</summary>
public static class Str
{
    private static readonly Lazy<Dictionary<string, string>> Ru = new(() => Load("ru"));
    private static readonly Lazy<Dictionary<string, string>> En = new(() => Load("en"));

    private static Dictionary<string, string> Load(string lang)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"Strings-linux.{lang}.json");
        return stream == null ? [] : JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [];
    }

    public static string L(string key)
    {
        var table = Loc.IsRussian() ? Ru.Value : En.Value;
        return table.TryGetValue(key, out var text) ? text : Loc.L(key);
    }

    public static string F(string key, params object?[] args) => Loc.Format(L(key), args);
}
