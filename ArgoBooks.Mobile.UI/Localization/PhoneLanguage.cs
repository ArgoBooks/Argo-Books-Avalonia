using System.Globalization;
using System.Reflection;
using System.Text.Json;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Shared.Localization;

namespace ArgoBooks.Mobile.UI.Localization;

/// <summary>The language the phone app shows: the phone's own unless Settings names one, read from the desktop's language files cut down to the phone's words.</summary>
public static class PhoneLanguage
{
    public const string PreferenceKey = "display.language";
    private const string ResourcePrefix = "ArgoBooks.Mobile.UI.Languages.";
    private const char ZeroWidthNonJoiner = '\u200C';

    private static readonly Assembly Resources = typeof(PhoneLanguage).Assembly;
    private static IReadOnlyDictionary<string, string> _english = new Dictionary<string, string>();
    private static IReadOnlyDictionary<string, string> _current = new Dictionary<string, string>();

    /// <summary>The language shown, as the language files name it: "en", "fr", "zh-Hans".</summary>
    public static string IsoCode { get; private set; } = "en";

    /// <summary>The culture month and day names are written in, which follows the language shown.</summary>
    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("en-US");

    /// <summary>Raised after the language shown changes, so text written by markup redraws.</summary>
    public static event EventHandler? Changed;

    /// <summary>Every language the app ships, English first and then by code.</summary>
    public static IReadOnlyList<string> Available { get; } = FindAvailable();

    /// <summary>The language chosen in Settings, or null when the app follows the phone.</summary>
    public static string? Chosen(IPreferences preferences)
    {
        var saved = preferences.GetString(PreferenceKey);
        return !string.IsNullOrEmpty(saved) && Available.Contains(saved) ? saved : null;
    }

    /// <summary>Saves the choice, null to follow the phone, and shows that language.</summary>
    public static void Choose(IPreferences preferences, string? isoCode)
    {
        if (isoCode is null)
            preferences.Remove(PreferenceKey);
        else
            preferences.SetString(PreferenceKey, isoCode);
        Load(preferences);
    }

    /// <summary>Shows the language chosen in Settings, or the phone's own language when none is.</summary>
    public static void Load(IPreferences preferences) => Use(Chosen(preferences) ?? FromCulture(CultureInfo.CurrentUICulture));

    /// <summary>Shows a language the app ships, or English for any other code.</summary>
    public static void Use(string isoCode)
    {
        var iso = Available.Contains(isoCode) ? isoCode : "en";
        if (_english.Count == 0)
            _english = Read("en");
        _current = iso == "en" ? _english : Read(iso);
        Culture = CultureFor(iso);
        var changed = iso != IsoCode;
        IsoCode = iso;
        if (changed)
            Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>The language file for a phone language, such as "zh-Hant" for Chinese in Taiwan, or "en" when the app has none.</summary>
    public static string FromCulture(CultureInfo culture)
    {
        for (var c = culture; !Equals(c, CultureInfo.InvariantCulture); c = c.Parent)
        {
            var name = c.Name;
            if (name.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
                return IsTraditionalChinese(culture.Name) ? "zh-Hant" : "zh-Hans";
            var iso = name switch
            {
                "nb" or "nn" => "no",
                "tl" => "fil",
                "iw" => "he",
                "in" => "id",
                _ => name
            };
            if (Available.Contains(iso))
                return iso;
        }
        return "en";
    }

    /// <summary>The language's own name for itself, such as "Français", for the language list.</summary>
    public static string NativeName(string isoCode)
    {
        var culture = isoCode == "en" ? CultureInfo.GetCultureInfo("en") : CultureFor(isoCode);
        var name = culture.NativeName;
        if (string.IsNullOrEmpty(name) || Equals(culture, CultureInfo.InvariantCulture))
            return isoCode;
        return char.ToUpper(name[0], culture) + name[1..];
    }

    /// <summary>The English text in the language shown, or the English text itself when it has no translation yet.</summary>
    public static string Translate(string text)
    {
        if (string.IsNullOrEmpty(text))
            return text;
        if (IsoCode == "en")
            return TranslationText.DecodeHtmlEntities(text);
        return TranslationText.Find(text, IsoCode, _current, _english) ?? TranslationText.DecodeHtmlEntities(text);
    }

    /// <summary>A word put inside a sentence, such as "expense" in "Discard this expense?", in lower case unless the language writes nouns with a capital.</summary>
    public static string MidSentence(string word) =>
        string.IsNullOrEmpty(word) || IsoCode is "de" or "lb" ? word : word.ToLower(Culture);

    private static bool IsTraditionalChinese(string name) =>
        name.Contains("Hant", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith("TW", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith("HK", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith("MO", StringComparison.OrdinalIgnoreCase);

    private static CultureInfo CultureFor(string isoCode)
    {
        CultureInfo culture;
        try
        {
            culture = CultureInfo.GetCultureInfo(isoCode == "en" ? "en-US" : isoCode);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.GetCultureInfo("en-US");
        }
        if (culture.DateTimeFormat.Calendar is GregorianCalendar || culture.OptionalCalendars.OfType<GregorianCalendar>().FirstOrDefault() is not { } gregorian)
            return culture;

        // The books are kept by the Western calendar, so Persian and Thai show its months and years rather than their own.
        var western = (CultureInfo)culture.Clone();
        western.DateTimeFormat.Calendar = gregorian;
        return CultureInfo.ReadOnly(western);
    }

    private static IReadOnlyList<string> FindAvailable()
    {
        var codes = Resources.GetManifestResourceNames()
            .Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal))
            .Select(n => n[ResourcePrefix.Length..^".json".Length])
            .Where(code => code != "en")
            .OrderBy(code => code, StringComparer.Ordinal)
            .ToList();
        codes.Insert(0, "en");
        return codes;
    }

    private static IReadOnlyDictionary<string, string> Read(string isoCode)
    {
        try
        {
            using var stream = Resources.GetManifestResourceStream(ResourcePrefix + isoCode + ".json");
            if (stream is null)
                return new Dictionary<string, string>();
            var texts = JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? new Dictionary<string, string>();
            // The app's text layout splits right-to-left words at a zero-width non-joiner and swaps their halves, so Persian shows a space there instead.
            foreach (var (key, value) in texts.Where(t => t.Value.Contains(ZeroWidthNonJoiner)).ToList())
                texts[key] = value.Replace(ZeroWidthNonJoiner, ' ');
            return texts;
        }
        catch (JsonException ex)
        {
            System.Diagnostics.Debug.WriteLine($"Reading the {isoCode} language file: {ex.Message}");
            return new Dictionary<string, string>();
        }
    }
}
