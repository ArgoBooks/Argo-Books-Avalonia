using System.Globalization;
using System.Text;

namespace ArgoBooks.Core.EInvoicing.Italian;

/// <summary>Fits text to the character ranges and lengths FatturaPA's schema allows.</summary>
internal static class FatturaPaText
{
    /// <summary>Basic Latin and Latin-1 only, as the schema's Latin types require; other characters are replaced by their nearest Latin form.</summary>
    public static string? Latin(string? text, int max)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var builder = new StringBuilder(text.Length);
        foreach (var c in text.Trim())
        {
            if (c is '\r' or '\n' or '\t')
                builder.Append(' ');
            else if (c <= '\u00FF' && !char.IsControl(c))
                builder.Append(c);
            else
                builder.Append(Replace(c));
        }

        var result = builder.ToString().Trim();
        return result.Length == 0 ? null : result.Length <= max ? result : result[..max].TrimEnd();
    }

    /// <summary>Basic Latin only, as the schema requires for numbers and codes.</summary>
    public static string? Basic(string? text, int max)
    {
        var latin = Latin(text, max * 2);
        if (latin == null)
            return null;

        var builder = new StringBuilder();
        foreach (var c in latin.Normalize(NormalizationForm.FormD))
        {
            if (c < '\u0080')
                builder.Append(c);
        }

        var result = builder.ToString().Trim();
        return result.Length == 0 ? null : result.Length <= max ? result : result[..max];
    }

    /// <summary>Splits long text into the schema's 200-character pieces, as Causale is written.</summary>
    public static IEnumerable<string> Pieces(string? text, int size)
    {
        var clean = Latin(text, int.MaxValue);
        if (clean == null)
            yield break;

        for (var start = 0; start < clean.Length; start += size)
            yield return clean.Substring(start, Math.Min(size, clean.Length - start)).Trim();
    }

    private static string Replace(char c) => c switch
    {
        '\u2018' or '\u2019' or '\u201A' or '\u2032' => "'",
        '\u201C' or '\u201D' or '\u201E' or '\u2033' => "\"",
        '\u2013' or '\u2014' or '\u2212' => "-",
        '\u2026' => "...",
        '\u20AC' => "EUR",
        '\u2022' => "*",
        '\u0141' => "L",
        '\u0142' => "l",
        '\u0110' => "D",
        '\u0111' => "d",
        '\u0152' => "OE",
        '\u0153' => "oe",
        '\u0131' => "i",
        _ => Decompose(c)
    };

    private static string Decompose(char c)
    {
        var builder = new StringBuilder();
        foreach (var part in c.ToString().Normalize(NormalizationForm.FormD))
        {
            if (part <= '\u00FF' && CharUnicodeInfo.GetUnicodeCategory(part) != UnicodeCategory.NonSpacingMark)
                builder.Append(part);
        }
        return builder.Length == 0 ? "?" : builder.ToString();
    }
}
