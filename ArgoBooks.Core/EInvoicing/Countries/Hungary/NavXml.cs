using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ArgoBooks.Core.EInvoicing.Nav;

/// <summary>The namespaces of NAV's Online Számla 3.0 schemas.</summary>
public static class NavXml
{
    public static readonly XNamespace ApiNs = "http://schemas.nav.gov.hu/OSA/3.0/api";
    public static readonly XNamespace CommonNs = "http://schemas.nav.gov.hu/NTCA/1.0/common";
    public static readonly XNamespace DataNs = "http://schemas.nav.gov.hu/OSA/3.0/data";
    public static readonly XNamespace BaseNs = "http://schemas.nav.gov.hu/OSA/3.0/base";
    public static readonly XNamespace AnnulNs = "http://schemas.nav.gov.hu/OSA/3.0/annul";

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>MonetaryType: up to 2 decimals.</summary>
    public static string Money(decimal value) => Clean(Math.Round(value, 2, MidpointRounding.AwayFromZero)).ToString("0.00", Invariant);

    /// <summary>QuantityType: up to 10 decimals.</summary>
    public static string Quantity(decimal value) => Clean(Math.Round(value, 10, MidpointRounding.AwayFromZero)).ToString("0.##########", Invariant);

    /// <summary>ExchangeRateType: up to 6 decimals.</summary>
    public static string Rate(decimal value) => Clean(Math.Round(value, 6, MidpointRounding.AwayFromZero)).ToString("0.######", Invariant);

    /// <summary>RateType: a fraction of one with up to 4 decimals, so 27% is 0.27.</summary>
    public static string Fraction(decimal percent) => Clean(Math.Round(percent / 100m, 4, MidpointRounding.AwayFromZero)).ToString("0.####", Invariant);

    /// <summary>Text cut to a schema's maximum length, or null when blank.</summary>
    public static string? Cut(string? text, int max)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var trimmed = Regex.Replace(text.Trim(), @"\s+", " ");
        return trimmed.Length <= max ? trimmed : trimmed[..max].TrimEnd();
    }

    private static decimal Clean(decimal value) => value == 0m ? 0m : value;
}

/// <summary>A Hungarian tax number (adószám): the 8-digit taxpayer ID, the VAT code and the county code.</summary>
public sealed record NavTaxNumber(string TaxpayerId, string? VatCode, string? CountyCode)
{
    public bool IsFull => VatCode != null && CountyCode != null;

    public override string ToString() => IsFull ? $"{TaxpayerId}-{VatCode}-{CountyCode}" : TaxpayerId;

    /// <summary>Reads 12345678-2-41, 12345678241, 12345678 or HU12345678, or returns null when the text is none of them.</summary>
    public static NavTaxNumber? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var value = text.Trim().ToUpperInvariant();
        if (value.StartsWith("HU", StringComparison.Ordinal))
            value = value[2..];
        var digits = new string(value.Where(char.IsDigit).ToArray());
        if (value.Any(ch => char.IsLetter(ch)))
            return null;
        return digits.Length switch
        {
            8 => new NavTaxNumber(digits, null, null),
            11 when digits[8] is >= '1' and <= '5' => new NavTaxNumber(digits[..8], digits[8..9], digits[9..]),
            _ => null
        };
    }

    /// <summary>The base:taxpayerId, base:vatCode and base:countyCode children of a TaxNumberType element.</summary>
    public IEnumerable<XElement> Elements()
    {
        yield return new XElement(NavXml.BaseNs + "taxpayerId", TaxpayerId);
        if (VatCode != null)
            yield return new XElement(NavXml.BaseNs + "vatCode", VatCode);
        if (CountyCode != null)
            yield return new XElement(NavXml.BaseNs + "countyCode", CountyCode);
    }
}
