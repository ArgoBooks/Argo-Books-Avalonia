using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>The registrations a new company most likely holds, from its country and province or state, for the owner to confirm.</summary>
public static class RegistrationSuggestions
{
    /// <summary>One home registration per agency the region's default sales code owes, or custom:{CC} for a country Argo Books hasn't checked.</summary>
    public static List<TaxRegistration> For(string? country, string? region, SalesTaxRulesService rules)
    {
        if (rules.For(country) is not { } file)
        {
            return Countries.Find(country) is { } known
                ? [Home(known.Code, TaxCodeCatalog.CustomPrefix + known.Code, SalesTaxFrequency.Quarterly, 1, "regular")]
                : [];
        }

        string? home = RegionCodes.Normalize(country, region);
        // A home company's own sales are in its own region, so a code for other regions says nothing about its agencies.
        TaxCodeRule? code = file.Codes.FirstOrDefault(c => c.IsDefault && c.ForSales && c.Within != TaxCodeRule.OtherRegion && Same(c.Region, home))
                            ?? file.Codes.FirstOrDefault(c => c.IsDefault && c.ForSales && c.Within != TaxCodeRule.OtherRegion && c.Region == null);

        List<string> agencyIds = code?.Parts
            .Select(p => file.Part(p.PartId))
            .OfType<TaxPartRule>()
            .Select(p => TaxCodeCatalog.AgencyOf(p, home))
            .Distinct()
            .ToList() ?? [];
        if (agencyIds.Count == 0)
        {
            agencyIds = file.Agencies.Where(a => !a.Optional && home != null && Same(a.Region, home)).Select(a => a.Id).ToList();
        }

        return agencyIds
            .Select(file.Agency)
            .OfType<TaxAgencyRule>()
            .Select(a => Home(file.Country, a.Id, a.DefaultFrequency, a.DefaultYearStartMonth, DefaultMethod(file, a)))
            .ToList();
    }

    /// <summary>Whether the country's rules give sales codes only by region, such as the US by state, so a company there must give its region.</summary>
    public static bool NeedsRegion(string? country, SalesTaxRulesService rules) =>
        rules.For(country) is { } file
        && file.Codes.Any(c => !string.IsNullOrEmpty(c.Region))
        && !file.Codes.Any(c => c.IsDefault && c.ForSales && string.IsNullOrEmpty(c.Region));

    /// <summary>Whether the company is in such a country without a region the rules know, so nothing can be suggested or dated for it yet.</summary>
    public static bool MissingRegion(CompanyInfo company, SalesTaxRulesService rules) =>
        NeedsRegion(company.Country, rules) && For(company.Country, company.ProvinceState, rules).Count == 0;

    private static string DefaultMethod(SalesTaxRules file, TaxAgencyRule agency) =>
        file.FilingMethods.FirstOrDefault(m => m.IsDefault && agency.FilingMethods.Contains(m.Id))?.Id
        ?? agency.FilingMethods.FirstOrDefault()
        ?? "regular";

    private static bool Same(string? a, string? b) =>
        a != null && b != null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static TaxRegistration Home(string country, string agencyId, SalesTaxFrequency frequency, int yearStartMonth, string methodId) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Country = country,
        AgencyId = agencyId,
        Frequency = frequency,
        YearStartMonth = yearStartMonth,
        FilingMethodId = methodId,
        IsHome = true
    };
}
