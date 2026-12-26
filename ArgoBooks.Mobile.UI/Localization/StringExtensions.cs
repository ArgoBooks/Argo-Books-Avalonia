using System.Globalization;

namespace ArgoBooks.Mobile.UI.Localization;

/// <summary>Puts English text into the language the phone shows: "Save changes".Translate().</summary>
public static class StringExtensions
{
    public static string Translate(this string text) => PhoneLanguage.Translate(text);

    /// <summary>"1 receipt" or "3 receipts", from the two texts already translated, the second holding {0} for the count; more values fill {1} onward.</summary>
    public static string Plural(int count, string one, string many, params object?[] more)
    {
        var number = count.ToString("N0", PhoneLanguage.Culture);
        object?[] args = [number, .. more];
        try
        {
            return string.Format(PhoneLanguage.Culture, count == 1 ? one : many, args);
        }
        catch (FormatException)
        {
            return count == 1 ? one : number + " " + many;
        }
    }

    /// <summary>Translates a text with numbered places, such as "{0} receipts", and fills them in.</summary>
    public static string TranslateFormat(this string text, params object?[] args)
    {
        var translated = PhoneLanguage.Translate(text);
        try
        {
            return string.Format(CultureInfo.CurrentCulture, translated, args);
        }
        catch (FormatException)
        {
            // A translation that lost one of its places falls back to the English wording rather than stopping the screen.
            return string.Format(CultureInfo.CurrentCulture, text, args);
        }
    }
}
