using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ProPlayer.Media;

/// <summary>
/// Lightweight JSON localization loader backed by <c>locales/&lt;lang&gt;.json</c>.
/// Falls back to English and then to the lookup key itself. Never throws.
/// </summary>
public static class Loc
{
    private static readonly HashSet<string> ConcreteLanguages = new(StringComparer.OrdinalIgnoreCase)
    {
        "ru", "en", "de", "es", "zh"
    };

    private static volatile Dictionary<string, string> _strings = new(StringComparer.Ordinal);
    private static volatile Dictionary<string, string> _fallback = new(StringComparer.Ordinal);

    public static string CurrentLanguage { get; private set; } = "en";

    public static IReadOnlyList<(string Code, string NativeName)> SupportedLanguages { get; } = new[]
    {
        ("auto", "Авто / Auto"),
        ("ru", "Русский"),
        ("en", "English"),
        ("de", "Deutsch"),
        ("es", "Español"),
        ("zh", "中文"),
    };

    /// <summary>
    /// Loads the specified language pack (<c>auto</c>, <c>ru</c>, <c>en</c>, <c>de</c>, <c>es</c>, <c>zh</c>)
    /// from <c>AppContext.BaseDirectory\locales</c>.
    /// </summary>
    public static void Load(string languageSetting)
    {
        string resolved = ResolveLanguage(languageSetting);
        var en = LoadPack("en");
        var selected = string.Equals(resolved, "en", StringComparison.OrdinalIgnoreCase)
            ? en
            : LoadPack(resolved);

        _fallback = en;
        _strings = selected.Count > 0 ? selected : en;
        CurrentLanguage = selected.Count > 0 ? resolved : "en";
    }

    /// <summary>Looks up a localized string by key, falling back to English then the key itself.</summary>
    public static string T(string key)
    {
        if (string.IsNullOrEmpty(key)) return "";
        if (_strings.TryGetValue(key, out var value)) return value;
        if (_fallback.TryGetValue(key, out var fb)) return fb;
        return key;
    }

    /// <summary>Looks up a localized format string by key and formats it with <paramref name="args"/>.</summary>
    public static string T(string key, params object[] args)
    {
        string template = T(key);
        if (args is null || args.Length == 0) return template;
        try
        {
            return string.Format(CultureInfo.CurrentCulture, template, args);
        }
        catch
        {
            return template;
        }
    }

    private static string ResolveLanguage(string? setting)
    {
        string code = (setting ?? "").Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(code) || code == "auto")
        {
            try
            {
                code = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLowerInvariant();
            }
            catch
            {
                code = "en";
            }
        }

        if (code.Length > 2 && code.Contains('-'))
            code = code[..code.IndexOf('-')];

        return ConcreteLanguages.Contains(code) ? code : "en";
    }

    private static Dictionary<string, string> LoadPack(string lang)
    {
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "locales", lang + ".json");
            if (!File.Exists(path)) return new(StringComparer.Ordinal);

            string json = File.ReadAllText(path, Encoding.UTF8);
            var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            if (dict is null) return new(StringComparer.Ordinal);
            return new Dictionary<string, string>(dict, StringComparer.Ordinal);
        }
        catch
        {
            return new(StringComparer.Ordinal);
        }
    }
}
