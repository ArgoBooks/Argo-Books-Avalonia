namespace ArgoBooks.Shared.Localization;

/// <summary>Puts the phone engine's messages into the phone's language once the phone app sets the translator; elsewhere they stay in English.</summary>
public static class SharedText
{
    public static Func<string, string> Translator { get; set; } = text => text;

    public static string Translate(string text) => string.IsNullOrEmpty(text) ? text : Translator(text);

    /// <summary>Fills in the numbered places of a text already translated, keeping it as it is when a translation lost one.</summary>
    public static string Fill(string translated, params object?[] args)
    {
        try
        {
            return string.Format(System.Globalization.CultureInfo.CurrentCulture, translated, args);
        }
        catch (FormatException)
        {
            return translated;
        }
    }
}
