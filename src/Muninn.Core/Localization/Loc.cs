using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Muninn.Core.Localization;

/// <summary>
/// The language of the texts the engine hands to the person (progress, errors, warnings, disc menus, suggested titles).
/// Catalogues are flat JSON files per area under Localization/en and Localization/es, embedded in this assembly.
/// Plural keys carry the CLDR category as a suffix (`files_one`, `files_other`) and are chosen by the argument named `count`.
/// The language is one per process (a desktop app has one person); the app sets it at start (MUNINN_LANG) and with the `app.setLocale` call.
/// </summary>
public static class Loc
{
    public const string English = "en";
    public const string Spanish = "es";

    private static readonly Lazy<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> Catalogs = new(Load);
    private static volatile string _current = Spanish;

    /// <summary>The language in use: "en" or "es". Spanish until told otherwise, so tools and tests that never set it keep their texts.</summary>
    public static string Current
    {
        get => _current;
        set => _current = Normalize(value);
    }

    public static bool IsEnglish => _current == English;

    /// <summary>
    /// The language a command-line run should speak: <paramref name="explicitTag"/> (a <c>--lang</c> option) first, then <c>MUNINN_LANG</c>
    /// (what the app passes), then the POSIX locale variables (<c>LC_ALL</c>, <c>LC_MESSAGES</c>, <c>LANG</c>), then <paramref name="system"/>
    /// (the user interface culture of the system).
    /// </summary>
    public static string FromEnvironment(string? explicitTag, Func<string, string?> environment, CultureInfo system)
    {
        if (!string.IsNullOrWhiteSpace(explicitTag))
        {
            return Normalize(explicitTag);
        }

        foreach (var name in new[] { "MUNINN_LANG", "LC_ALL", "LC_MESSAGES", "LANG" })
        {
            var value = environment(name);
            // "C" and "POSIX" say nothing about a language
            if (!string.IsNullOrWhiteSpace(value) && value is not ("C" or "POSIX") && !value.StartsWith("C.", StringComparison.Ordinal))
            {
                return Normalize(value);
            }
        }

        return Normalize(system.Name);
    }

    /// <summary>"es", "es-ES", "es_MX" give Spanish; anything else English.</summary>
    public static string Normalize(string? tag)
    {
        var primary = (tag ?? string.Empty).Trim().ToLowerInvariant().Split('-', '_', '.', '@')[0];
        return primary == Spanish ? Spanish : English;
    }

    public static CultureInfo Culture => CultureFor(_current);

    private static readonly Dictionary<string, CultureInfo> Cultures = new();

    /// <summary>
    /// The number formatting of a language. The server runs with invariant globalisation (no ICU), where <c>GetCultureInfo("es-ES")</c> throws,
    /// so the invariant culture is cloned with the decimal and group separators of the language.
    /// </summary>
    public static CultureInfo CultureFor(string language)
    {
        var lang = Normalize(language);
        lock (Cultures)
        {
            if (!Cultures.TryGetValue(lang, out var culture))
            {
                try
                {
                    culture = CultureInfo.ReadOnly(CultureInfo.GetCultureInfo(lang == English ? "en-GB" : "es-ES"));
                }
                catch (CultureNotFoundException)
                {
                    var clone = (CultureInfo)CultureInfo.InvariantCulture.Clone();
                    clone.NumberFormat.NumberDecimalSeparator = lang == English ? "." : ",";
                    clone.NumberFormat.NumberGroupSeparator = lang == English ? "," : ".";
                    culture = CultureInfo.ReadOnly(clone);
                }

                Cultures[lang] = culture;
            }

            return culture;
        }
    }

    /// <summary>The message for <paramref name="key"/> in the current language, with {name} placeholders filled from <paramref name="args"/>.</summary>
    public static string T(string key, params (string Name, object? Value)[] args) => For(_current, key, args);

    public static string For(string language, string key, params (string Name, object? Value)[] args)
    {
        var lang = Normalize(language);
        var count = args.Where(a => a.Name == "count").Select(a => a.Value).FirstOrDefault();
        var text = count is null ? null : Plural(lang, key, Convert.ToDouble(count, CultureInfo.InvariantCulture));
        text ??= Find(lang, key) ?? Find(English, key) ?? Find(Spanish, key);
        if (text is null)
        {
            return key;
        }

        return Fill(text, args, lang);
    }

    /// <summary>Picks between two texts already written in both languages (for places that hold a phrase set rather than catalogue keys).</summary>
    public static string Pick(string english, string spanish) => _current == English ? english : spanish;

    /// <summary>All the keys of a language (plural variants as written), for the tests that compare the catalogues.</summary>
    public static IReadOnlyCollection<string> Keys(string language) => Catalogs.Value[Normalize(language)].Keys.ToArray();

    public static IReadOnlyDictionary<string, string> Messages(string language) => Catalogs.Value[Normalize(language)];

    private static string? Plural(string lang, string key, double count)
    {
        // English and Spanish both use "one" for exactly 1 and "other" for the rest (Spanish "many" is only for very large round numbers and reads the same).
        var category = Math.Abs(count - 1) < 1e-9 ? "one" : "other";
        return Find(lang, $"{key}_{category}") ?? Find(lang, $"{key}_other") ?? Find(lang, key);
    }

    private static string? Find(string lang, string key) => Catalogs.Value[lang].TryGetValue(key, out var text) ? text : null;

    private static string Fill(string text, (string Name, object? Value)[] args, string lang)
    {
        if (args.Length == 0)
        {
            return text;
        }

        var culture = CultureFor(lang);
        return Regex.Replace(text, @"\{(\w+)\}", m =>
        {
            foreach (var (name, value) in args)
            {
                if (name == m.Groups[1].Value)
                {
                    return value is IFormattable f ? f.ToString(null, culture) : value?.ToString() ?? string.Empty;
                }
            }

            return m.Value;
        });
    }

    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Load()
    {
        var result = new Dictionary<string, IReadOnlyDictionary<string, string>>();
        var assembly = typeof(Loc).Assembly;
        foreach (var lang in new[] { English, Spanish })
        {
            var merged = new Dictionary<string, string>();
            foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith($"i18n/{lang}/", StringComparison.Ordinal)))
            {
                using var stream = assembly.GetManifestResourceStream(name)!;
                foreach (var pair in JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? new())
                {
                    merged[pair.Key] = pair.Value;
                }
            }

            result[lang] = merged;
        }

        return result;
    }
}
