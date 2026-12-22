using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>One part of a code as it stands on a date: who it is owed to and at what rate.</summary>
public record ResolvedPart(string AgencyId, string PartId, string Name, decimal Percent, decimal ClaimableShare);

/// <summary>A tax code as it stands on a date, with its name filled in and each part's rate and agency.</summary>
public record ResolvedTaxCode(
    string Id,
    string Name,
    TaxTreatment Treatment,
    string Country,
    string? Region,
    IReadOnlyList<ResolvedPart> Parts,
    string? InvoiceNote)
{
    /// <summary>The combined percent of the parts.</summary>
    public decimal Percent => Parts.Sum(p => p.Percent);
}

/// <summary>The tax codes a company can use: those of the rules files it is registered under, and its own custom codes.</summary>
public class TaxCodeCatalog(CompanyData data, SalesTaxRulesService? rules = null)
{
    /// <summary>Starts the id of a code or agency the company made itself.</summary>
    public const string CustomPrefix = "custom:";

    /// <summary>The share of a new custom part's tax that can be claimed back: 0 where the country's tax is a sales tax, otherwise 1.</summary>
    public static decimal DefaultClaimableShare(string? country)
    {
        // Puerto Rico has rules but is not in the country list, so its code is named here.
        string? name = string.Equals(country?.Trim(), "PR", StringComparison.OrdinalIgnoreCase) ? "Puerto Rico" : Countries.Find(country)?.Name;
        return TaxSystems.For(name) == TaxSystem.SalesTax ? 0m : 1m;
    }

    private readonly SalesTaxRulesService _rules = rules ?? SalesTaxRulesService.Shared;

    /// <summary>The code with the rates in force on the date, or null when no code has that id.</summary>
    public ResolvedTaxCode? Resolve(string? codeId, DateTime date)
    {
        if (string.IsNullOrWhiteSpace(codeId))
        {
            return null;
        }

        if (data.TaxCodes.FirstOrDefault(c => c.Id == codeId) is { } custom)
        {
            return Resolve(custom);
        }

        int colon = codeId.IndexOf(':');
        if (colon <= 0 || codeId.StartsWith(CustomPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        SalesTaxRules? file = _rules.For(codeId[..colon]);
        TaxCodeRule? code = file?.Code(codeId[(colon + 1)..]);
        return file == null || code == null ? null : Resolve(file, code, date);
    }

    public IReadOnlyList<ResolvedTaxCode> ForSales(DateTime date) => List(date, c => c.ForSales);

    public IReadOnlyList<ResolvedTaxCode> ForPurchases(DateTime date) => List(date, c => c.ForPurchases);

    /// <summary>The rules files of the home country and every country the company is registered in, home first.</summary>
    private IEnumerable<SalesTaxRules> Files()
    {
        IEnumerable<string?> countries = new[] { data.Settings.Company.Country }
            .Concat(data.Settings.Company.SalesTaxRegistrations.Select(r => r.Country));
        return countries
            .Select(_rules.For)
            .OfType<SalesTaxRules>()
            .DistinctBy(r => r.Country);
    }

    private List<ResolvedTaxCode> List(DateTime date, Func<TaxCodeRule, bool> use) =>
        Files()
            .SelectMany(file => file.Codes.Where(use).Select(code => Resolve(file, code, date)))
            .Concat(data.TaxCodes.Select(Resolve))
            .ToList();

    private ResolvedTaxCode Resolve(SalesTaxRules file, TaxCodeRule code, DateTime date)
    {
        string? homeRegion = HomeRegion(file);
        var parts = new List<ResolvedPart>();
        foreach (CodePartRule codePart in code.Parts)
        {
            if (file.Part(codePart.PartId) is not { } part)
            {
                continue;
            }

            parts.Add(new ResolvedPart(AgencyOf(part, homeRegion), part.Id, part.Name, part.PercentOn(date) ?? 0m,
                codePart.ClaimableShare ?? part.ClaimableShare));
        }

        return new ResolvedTaxCode($"{file.Country}:{code.Id}", TaxCodeNames.Resolve(file, code, date), code.Treatment,
            file.Country, code.Region, parts, code.InvoiceNote);
    }

    private static ResolvedTaxCode Resolve(TaxCode code) =>
        new(code.Id, code.Name, code.Treatment, code.Country, code.Region,
            code.Parts.Select(p => new ResolvedPart(p.AgencyId, p.Id, p.Name, p.Percent, p.ClaimableShare)).ToList(),
            null);

    /// <summary>The agency a part is owed to by a business based in the region, such as Revenu Québec for GST in Quebec.</summary>
    public static string AgencyOf(TaxPartRule part, string? homeRegion)
    {
        if (homeRegion == null || part.AgencyForHomeRegion == null)
        {
            return part.AgencyId;
        }

        return part.AgencyForHomeRegion
            .FirstOrDefault(kv => string.Equals(kv.Key, homeRegion, StringComparison.OrdinalIgnoreCase))
            .Value ?? part.AgencyId;
    }

    // The home region only changes the agency for a company based in the file's own country.
    private string? HomeRegion(SalesTaxRules file) =>
        _rules.For(data.Settings.Company.Country)?.Country == file.Country
            ? RegionCodes.Normalize(data.Settings.Company.Country, data.Settings.Company.ProvinceState)
            : null;
}
