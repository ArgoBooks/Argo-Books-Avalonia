using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.EInvoicing.Codes;

/// <summary>Finds a tax code's e-invoice codes as they stand on a date.</summary>
public static class TaxCodeEInvoices
{
    // Reverse charge is left out because Poland splits it between domestic (oo) and supplies taxed abroad (np I, np II).
    private static readonly Dictionary<string, string> KsefByCategory = new()
    {
        ["Z"] = "0 KR", ["E"] = "zw", ["K"] = "0 WDT", ["G"] = "0 EX", ["O"] = "np I"
    };

    /// <summary>The e-invoice codes of a built-in or custom tax code on a date, or null when the code is unknown or a custom code has none that can be worked out.</summary>
    public static TaxCodeEInvoice? For(CompanyData data, string? taxCodeId, DateTime date, SalesTaxRulesService? rules = null)
    {
        rules ??= SalesTaxRulesService.Shared;
        if (string.IsNullOrWhiteSpace(taxCodeId) || new TaxCodeCatalog(data, rules).Resolve(taxCodeId, date) is not { } code)
            return null;

        EInvoiceCountry? country = EInvoiceCountries.FromName(code.Country);
        TaxCodeEInvoice? block = Stored(data, rules, taxCodeId) is { } stored ? Copy(stored) : Suggest(country, code.Treatment, code.Percent);
        if (block == null)
            return null;

        MatchRate(block, country, code.Percent);
        if (EInvoiceCodeLists.TakesReason(block.Category) && string.IsNullOrWhiteSpace(block.VatexReason) && !string.IsNullOrWhiteSpace(code.InvoiceNote))
            block.VatexReason = code.InvoiceNote;
        return block;
    }

    /// <summary>The codes a tax code of this treatment and rate most likely takes, or null when the treatment leaves the category open.</summary>
    public static TaxCodeEInvoice? Suggest(EInvoiceCountry? country, TaxTreatment treatment, decimal percent)
    {
        string? category = treatment switch
        {
            TaxTreatment.Standard or TaxTreatment.Reduced or TaxTreatment.PartlyClaimable when percent > 0 => "S",
            // A CFDI line is taxed at 0% or exempt with nothing more to choose, so a Mexican code's treatment settles its category.
            TaxTreatment.ZeroRated when country == EInvoiceCountry.Mexico => "Z",
            TaxTreatment.Exempt when country == EInvoiceCountry.Mexico => "E",
            TaxTreatment.OutOfScope => "O",
            TaxTreatment.ReverseCharge => "AE",
            _ => null
        };
        return category == null ? null : WithDefaults(country, category, percent);
    }

    /// <summary>A block for the category with the VATEX code and the country code it always takes; codes that depend on the supply are left for the owner to pick.</summary>
    public static TaxCodeEInvoice WithDefaults(EInvoiceCountry? country, string category, decimal percent)
    {
        var block = new TaxCodeEInvoice { Category = category, Vatex = EInvoiceCodeLists.VatexOf(category) };
        switch (country)
        {
            case EInvoiceCountry.Poland:
                block.KsefP12 = category == "S" ? RateCode(EInvoiceCodeLists.KsefRates, string.Empty, percent) : KsefByCategory.GetValueOrDefault(category);
                break;
            case EInvoiceCountry.Hungary:
                block.NavCase = category switch
                {
                    "S" or "Z" => "percentage", "K" => "vatExemption:KBAET", "G" => "vatExemption:EAM", "O" => "vatOutOfScope:ATK",
                    _ => null
                };
                break;
            case EInvoiceCountry.Italy:
                block.ItalyNatura = category switch { "E" => "N4", "K" => "N3.2", "G" => "N3.1", "O" => "N2.2", _ => null };
                break;
            case EInvoiceCountry.Greece:
                block.MyDataVatCategory = category == "S" ? MyDataCategoryFor(percent) : 7;
                block.MyDataExemption = category switch { "K" => 14, "G" => 8, "O" => 1, _ => null };
                break;
            case EInvoiceCountry.Croatia:
                block.HrCategoryName = category == "S" ? RateCode(EInvoiceCodeLists.CroatianCategories, "HR:PDV", percent) : "HR:" + category;
                break;
            case EInvoiceCountry.Mexico:
                block.Vatex = null;
                block.MexicoObjetoImp = category == "O" ? "01" : "02";
                break;
        }

        return block;
    }

    /// <summary>True when the block carries everything the country's file needs for a tax code.</summary>
    public static bool IsComplete(EInvoiceCountry country, TaxCodeEInvoice? block)
    {
        if (block == null || !EInvoiceCodeLists.Categories.Contains(block.Category))
            return false;
        // A CFDI carries no exemption reason, only the exempt factor.
        if (block.Category == "E" && block.Vatex == null && string.IsNullOrWhiteSpace(block.VatexReason) && country != EInvoiceCountry.Mexico)
            return false;

        return country switch
        {
            EInvoiceCountry.Poland => EInvoiceCodeLists.Contains(EInvoiceCodeLists.KsefRates, block.KsefP12),
            EInvoiceCountry.Hungary => EInvoiceCodeLists.Contains(EInvoiceCodeLists.NavCases, block.NavCase),
            EInvoiceCountry.Italy => block.Category == "S" || EInvoiceCodeLists.Contains(EInvoiceCodeLists.ItalyNatura, block.ItalyNatura),
            EInvoiceCountry.Greece => block.MyDataVatCategory is >= 1 and <= 10 && (block.MyDataVatCategory != 7 || block.MyDataExemption is >= 1 and <= 31),
            EInvoiceCountry.Croatia => block.Category is not ("E" or "O") || EInvoiceCodeLists.Contains(EInvoiceCodeLists.CroatianCategories, block.HrCategoryName),
            EInvoiceCountry.Mexico => EInvoiceCodeLists.Contains(EInvoiceCodeLists.MexicoObjetoImp, block.MexicoObjetoImp),
            _ => true
        };
    }

    private static TaxCodeEInvoice? Stored(CompanyData data, SalesTaxRulesService rules, string taxCodeId)
    {
        if (data.TaxCodes.FirstOrDefault(c => c.Id == taxCodeId) is { } custom)
            return custom.EInvoice;

        // A product kind code charged with the owner's local rate keeps the kind code's category.
        string kindId = TaxCodeCatalog.KindPart(taxCodeId);
        int colon = kindId.IndexOf(':');
        return colon > 0 ? rules.For(kindId[..colon])?.Code(kindId[(colon + 1)..])?.EInvoice : null;
    }

    // A code's rate can change while its category stays, as Croatia's gas moves from 5% to 13%, so the codes that name a rate follow the rate in force.
    private static void MatchRate(TaxCodeEInvoice block, EInvoiceCountry? country, decimal percent)
    {
        if (block.Category is not ("S" or "Z"))
            return;

        bool rated = percent > 0;
        block.Category = rated ? "S" : "Z";
        switch (country)
        {
            case EInvoiceCountry.Poland:
                block.KsefP12 = rated
                    ? RateCode(EInvoiceCodeLists.KsefRates, string.Empty, percent) ?? block.KsefP12
                    : block.KsefP12 is { Length: > 0 } p12 && char.IsDigit(p12[0]) ? "0 KR" : block.KsefP12;
                break;
            case EInvoiceCountry.Croatia:
                block.HrCategoryName = rated
                    ? RateCode(EInvoiceCodeLists.CroatianCategories, "HR:PDV", percent) ?? block.HrCategoryName
                    : block.HrCategoryName?.StartsWith("HR:PDV", StringComparison.Ordinal) == true ? "HR:Z" : block.HrCategoryName;
                break;
            case EInvoiceCountry.Greece when rated && (block.MyDataVatCategory is not { } category || EInvoiceCodeLists.MyDataRate(category) != percent):
                block.MyDataVatCategory = MyDataCategoryFor(percent) ?? block.MyDataVatCategory;
                block.MyDataExemption = null;
                break;
            case EInvoiceCountry.Greece when !rated && block.MyDataVatCategory is { } category && EInvoiceCodeLists.MyDataRate(category) != null:
                block.MyDataVatCategory = 7;
                break;
        }
    }

    private static string? RateCode(IReadOnlyList<EInvoiceCode> list, string prefix, decimal percent)
    {
        string code = prefix + percent.ToString("0.####", CultureInfo.InvariantCulture);
        return EInvoiceCodeLists.Contains(list, code) ? code : null;
    }

    // Greece's two 4% categories are the island rate (6) and the Law 5057/2023 rate (10); a rate alone gives the island one, as the commoner.
    private static int? MyDataCategoryFor(decimal percent) =>
        Enumerable.Range(1, 10).Cast<int?>().FirstOrDefault(c => EInvoiceCodeLists.MyDataRate(c!.Value) == percent);

    private static TaxCodeEInvoice Copy(TaxCodeEInvoice block) =>
        JsonSerializer.Deserialize<TaxCodeEInvoice>(JsonSerializer.SerializeToUtf8Bytes(block))!;
}
