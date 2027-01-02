using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.EInvoicing.Singapore;

/// <summary>Singapore's business numbers and InvoiceNow codes: the UEN, the Peppol ID made from it, and the GST codes IRAS files data under.</summary>
public static partial class SingaporeIds
{
    /// <summary>The Peppol scheme IMDA registers Singapore participants under.</summary>
    public const string PeppolScheme = "0195";

    /// <summary>What IRAS takes in place of a customer's name and number for a sale to a person.</summary>
    public const string Unnamed = "NA";

    /// <summary>A UEN tidied up: capitals, no spaces, or null when it isn't a business (9 characters), company (10) or other entity (10, from R, S or T) number.</summary>
    public static string? Uen(string? value)
    {
        string uen = new((value ?? string.Empty).Where(char.IsAsciiLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
        return UenPattern().IsMatch(uen) ? uen : null;
    }

    /// <summary>The Peppol ID a business with this UEN is registered under, such as 0195:SGUEN202415877K.</summary>
    public static string PeppolId(string uen) => $"{PeppolScheme}:{PeppolValue(uen)}";

    /// <summary>The part of the Peppol ID after the scheme, such as SGUEN202415877K.</summary>
    public static string PeppolValue(string uen) => "SGUEN" + uen;

    /// <summary>The PINT SG code for a sale's GST category, such as SR for standard-rated.</summary>
    public static string SalesCode(string category) => category.Trim() switch
    {
        EInvoiceVatCategories.Standard => "SR",
        EInvoiceVatCategories.Zero or EInvoiceVatCategories.Export => "ZR",
        EInvoiceVatCategories.Exempt => "ES33",
        EInvoiceVatCategories.OutOfScope => "OS",
        var other => other
    };

    /// <summary>The IRAS purchase code for a purchase's tax treatment: TX claimable, BL disallowed, IM imports through Customs, NR from a supplier not registered for GST.</summary>
    public static string PurchaseCode(TaxTreatment? treatment, bool claimed, bool import, bool supplierRegistered) => treatment switch
    {
        _ when import => "IM",
        TaxTreatment.PartlyClaimable when !claimed => "BL",
        TaxTreatment.ReverseCharge => "TXRC-TS",
        TaxTreatment.Exempt => "EP",
        TaxTreatment.OutOfScope or null when !supplierRegistered => "NR",
        TaxTreatment.OutOfScope or null => "OP",
        _ => "TX"
    };

    /// <summary>A UUID made from the parts, the same every time, so a document sent again after a lost answer reaches IRAS under the UUID it already has.</summary>
    public static string NameGuid(params string?[] parts)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\u001f', parts.Select(p => p ?? string.Empty))));
        hash[6] = (byte)((hash[6] & 0x0F) | 0x80);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        var hex = Convert.ToHexStringLower(hash.AsSpan(0, 16));
        return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..]}";
    }

    /// <summary>What tells the company's documents apart from another company's in <see cref="NameGuid"/>.</summary>
    public static string CompanyKey(CompanyData data) => data.Settings.CompanyId ?? data.Settings.Company.Name;

    [GeneratedRegex("^([0-9]{8}[A-Z]|[0-9]{9}[A-Z]|[RST][0-9]{2}[A-Z]{2}[0-9]{4}[A-Z])$")]
    private static partial Regex UenPattern();
}
