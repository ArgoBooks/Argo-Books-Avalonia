using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Codes;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.EInvoicing.Romanian;

/// <summary>A Romanian fiscal code (CUI or CIF): its digits, and whether it was written with the RO prefix a VAT payer uses.</summary>
public sealed record RomanianCui(string Digits, bool VatPayer)
{
    public override string ToString() => VatPayer ? "RO" + Digits : Digits;

    /// <summary>The code in a number as people type it, such as "RO 123 456 78", or null when it holds no code of 2 to 10 digits.</summary>
    public static RomanianCui? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var clean = new string(text.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        var vat = clean.StartsWith("RO", StringComparison.Ordinal);
        var digits = vat ? clean[2..] : clean;
        return digits.Length is >= 2 and <= 10 && digits.All(char.IsAsciiDigit) ? new RomanianCui(digits, vat) : null;
    }

    /// <summary>The company's own code, from its home tax registration or the national tax ID on the e-invoicing page.</summary>
    public static RomanianCui? Of(CompanyData data) =>
        Parse(SalesTaxRegistrations.Of(data).FirstOrDefault(r => r.IsHome && !r.IsOss && !string.IsNullOrWhiteSpace(r.Number))?.Number)
        ?? Parse(data.Settings.Company.EInvoicing?.NationalTaxId);
}

/// <summary>The codes Romanian invoices carry for people and places.</summary>
public static partial class RomanianCodes
{
    /// <summary>The code an invoice carries for a consumer who gives no tax code (Law 88/2026, art. III pt. 1).</summary>
    public const string NoCode = "0000000000000";

    /// <summary>The 13-digit personal number (CNP) in a text, or null when there isn't one.</summary>
    public static string? Cnp(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var digits = new string(text.Where(char.IsAsciiDigit).ToArray());
        return digits.Length == 13 && text.Trim().All(c => char.IsAsciiDigit(c) || c is ' ' or '.' or '-') ? digits : null;
    }

    /// <summary>The ISO 3166-2:RO code for a county written as its code, its name or its car plate letters, or null when it isn't one.</summary>
    public static string? County(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var value = text.Trim();
        foreach (var county in EInvoiceCodeLists.RomanianCounties)
        {
            if (string.Equals(county.Code, value, StringComparison.OrdinalIgnoreCase)
                || string.Equals(county.Code[3..], value, StringComparison.OrdinalIgnoreCase)
                || Same(county.Label, value))
                return county.Code;
        }
        return Same("Bucharest", value) || Same("Municipiul București", value) ? "RO-B" : null;
    }

    /// <summary>A Bucharest sector written as "Sector 3", "Sectorul 3" or "sector3", in the form SECTOR3 the CIUS-RO rules ask for.</summary>
    public static string? Sector(string? city)
    {
        if (string.IsNullOrWhiteSpace(city))
            return null;
        var clean = Plain(city).Replace(" ", "", StringComparison.Ordinal).Replace(".", "", StringComparison.Ordinal);
        var match = SectorPattern().Match(clean);
        return match.Success ? "SECTOR" + match.Groups[1].Value : null;
    }

    [System.Text.RegularExpressions.GeneratedRegex("SEC(?:T(?:OR(?:UL)?)?)?([1-6])(?![0-9])")]
    private static partial System.Text.RegularExpressions.Regex SectorPattern();

    private static bool Same(string a, string b) => Plain(a) == Plain(b);

    // Romanian is written both with and without its diacritics, and with ş or ș, so names compare without them.
    private static string Plain(string text)
    {
        var decomposed = text.Trim().Normalize(System.Text.NormalizationForm.FormD);
        return new string(decomposed.Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray())
            .ToUpperInvariant();
    }
}
