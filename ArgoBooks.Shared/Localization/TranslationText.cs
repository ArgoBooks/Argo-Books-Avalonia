using System.Globalization;
using System.Text.RegularExpressions;

namespace ArgoBooks.Shared.Localization;

/// <summary>How an English label finds its translation in a language file, shared by the desktop and the phone so both read the same files.</summary>
public static partial class TranslationText
{
    [GeneratedRegex(@"[^\w{}]")]
    private static partial Regex NonWordCharactersRegex();

    /// <summary>Gets the language file key for an English text, such as "str_savechanges" for "Save changes".</summary>
    public static string GetStringKey(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "";

        // Replace & with "amp" to match server-side key generation
        var processedText = DecodeHtmlEntities(text).ToLowerInvariant().Replace("&", "amp");

        // Remove non-word characters (except placeholders like {0})
        var cleanText = NonWordCharactersRegex().Replace(processedText, "");

        if (cleanText.Length > 50)
            cleanText = cleanText[..50];

        return $"str_{cleanText}";
    }

    /// <summary>Finds the translation of an English text in a language file, or null; the English file tells when the text is another spelling of its key's label.</summary>
    public static string? Find(string text, string isoCode, IReadOnlyDictionary<string, string> language, IReadOnlyDictionary<string, string> english)
    {
        if (string.IsNullOrEmpty(text))
            return null;

        var decoded = DecodeHtmlEntities(text);
        var key = GetStringKey(text);
        if (!language.TryGetValue(key, out var found))
            return null;

        var result = DecodeHtmlEntities(found);
        return english.TryGetValue(key, out var source) && DecodeHtmlEntities(source) is var englishText && englishText != decoded
            ? MatchVariant(result, englishText, decoded, isoCode)
            : result;
    }

    /// <summary>Fits a translation to another spelling of its label that shares the key, keeping the caller's marks and capitals.</summary>
    public static string MatchVariant(string translation, string english, string text, string isoCode)
    {
        var (textPrefix, textCore, textSuffix) = SplitMarks(text);
        var (englishPrefix, englishCore, englishSuffix) = SplitMarks(english);

        if (!SameWords(textCore, englishCore))
            return text;
        if (textCore.Length == 0 || englishCore.Length == 0)
            return translation;

        var marksDiffer = textPrefix != englishPrefix || textSuffix != englishSuffix;
        var body = marksDiffer ? SplitMarks(translation).Core : translation;
        if (body.Length == 0)
            return translation;

        if (IsAllCaps(textCore) && !IsAllCaps(englishCore))
            body = body.ToUpper(CultureFor(isoCode));
        else if (char.IsLower(textCore[0]) && char.IsUpper(englishCore[0]) && char.IsUpper(body[0]) && !NounCapitalLanguages.Contains(isoCode))
            body = char.ToLower(body[0], CultureFor(isoCode)) + body[1..];
        else if (char.IsUpper(textCore[0]) && char.IsLower(englishCore[0]) && char.IsLower(body[0]))
            body = char.ToUpper(body[0], CultureFor(isoCode)) + body[1..];

        return marksDiffer ? textPrefix + body + textSuffix : body;
    }

    /// <summary>Decodes the XML entities a markup extension can hand over undecoded.</summary>
    public static string DecodeHtmlEntities(string text)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains('&'))
            return text;

        return text
            .Replace("&amp;", "&")
            .Replace("&lt;", "<")
            .Replace("&gt;", ">")
            .Replace("&quot;", "\"")
            .Replace("&apos;", "'");
    }

    /// <summary>Languages that write every noun with a capital, where lowering the first letter would be a spelling mistake.</summary>
    private static readonly HashSet<string> NounCapitalLanguages = new(StringComparer.OrdinalIgnoreCase) { "de", "lb" };

    /// <summary>Splits off the marks before and after a label's words, such as "← ", "(", "...", " #", "?" or " ($)".</summary>
    private static (string Prefix, string Core, string Suffix) SplitMarks(string text)
    {
        var start = 0;
        while (start < text.Length && !char.IsLetterOrDigit(text[start]) && text[start] != '{')
            start++;

        var end = text.Length;
        while (end > start && !char.IsLetterOrDigit(text[end - 1]) && text[end - 1] != '}')
            end--;

        return (text[..start], text[start..end], text[end..]);
    }

    private static bool SameWords(string a, string b) =>
        a.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).SequenceEqual(b.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant));

    private static bool IsAllCaps(string text) =>
        text.Any(char.IsLetter) && !text.Any(char.IsLower);

    private static CultureInfo CultureFor(string isoCode)
    {
        try { return CultureInfo.GetCultureInfo(isoCode); }
        catch (CultureNotFoundException) { return CultureInfo.InvariantCulture; }
    }
}
