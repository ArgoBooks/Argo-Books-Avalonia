using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.Czech;

/// <summary>Czech business numbers: the IČO every business has and the DIČ a VAT payer prints.</summary>
public static class CzechIds
{
    /// <summary>The agency id of the Czech Financial Administration in the sales tax rules.</summary>
    public const string VatAgencyId = "cz-fs";

    /// <summary>The words a sole trader with a trade licence prints, as § 435(1) of the Civil Code asks for the register the business is entered in.</summary>
    public const string TradeRegisterEntry = "Fyzická osoba zapsaná v živnostenském rejstříku";

    /// <summary>The line a business that is not a VAT payer prints, which no law requires but customers expect.</summary>
    public const string NotVatPayerLine = "Nejsem plátce DPH.";

    public const string IcoMessage = "An IČO has 8 digits.";

    public static bool IsCzechia(string? country) => Countries.Find(country)?.Code == "CZ";

    /// <summary>The digits of an IČO, padded to 8 with leading zeros as the registers write a shorter one.</summary>
    public static string CleanIco(string? text)
    {
        var digits = string.Concat((text ?? "").Where(char.IsDigit));
        return digits.Length is > 0 and < 8 ? digits.PadLeft(8, '0') : digits;
    }

    public static bool IsIco(string? text) => CleanIco(text).Length == 8;

    /// <summary>The DIČ of the company's Czech VAT registration, or null for a business that is not a VAT payer.</summary>
    public static string? Dic(CompanyData data) =>
        SalesTaxRegistrations.Of(data).FirstOrDefault(r => r.IsHome && !r.IsOss && r.AgencyId == VatAgencyId)?.Number?.Trim() is { Length: > 0 } number
            ? number
            : null;

    /// <summary>True when the company is registered with the Czech Financial Administration for VAT.</summary>
    public static bool IsVatPayer(CompanyData data) =>
        SalesTaxRegistrations.Of(data).Any(r => r.IsHome && !r.IsOss && r.AgencyId == VatAgencyId);
}
