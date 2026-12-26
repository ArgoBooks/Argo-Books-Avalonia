using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>The registrations a new company most likely holds, from its country and province or state, for the owner to confirm.</summary>
public static class RegistrationSuggestions
{
    // These states charge no statewide sales tax, so their own sales take the no-tax code and need no registration.
    private static readonly HashSet<string> UsStatesWithoutSalesTax = new(StringComparer.OrdinalIgnoreCase) { "AK", "DE", "MT", "NH", "OR" };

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
        // A home company's own sales are in its own region, so a code for other regions says nothing about its agencies; a services-only default leaves out taxes on goods.
        TaxCodeRule? code = file.Codes.FirstOrDefault(c => c.IsDefault && c.ForSales && c.Within != TaxCodeRule.OtherRegion && c.Supply != TaxCodeRule.Services && Same(c.Region, home))
                            ?? file.Codes.FirstOrDefault(c => c.IsDefault && c.ForSales && c.Within != TaxCodeRule.OtherRegion && c.Supply != TaxCodeRule.Services && c.Region == null
                                                              && TaxCodeChooser.CountryWide(file, c, home));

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

        // A region with a sales tax the file holds no agency for files with the owner's own agency, as a country Argo Books hasn't checked does.
        if (agencyIds.Count == 0 && ByRegion(file, home) && IsUnchecked(file, RegionCodes.Known(country, region)))
        {
            return [Home(file.Country, TaxCodeCatalog.CustomPrefix + file.Country, SalesTaxFrequency.Quarterly, 1, "regular")];
        }

        return agencyIds
            .Select(file.Agency)
            .OfType<TaxAgencyRule>()
            .Select(a => Home(file.Country, a.Id, a.DefaultFrequency, a.DefaultYearStartMonth, DefaultMethod(file, a)))
            .Select(r =>
            {
                r.CashBasis = file.FilingMethods.FirstOrDefault(m => m.Id == r.FilingMethodId)?.CashBasisOnly == true;
                return r;
            })
            .ToList();
    }

    /// <summary>Whether the country's rules give sales codes only by region, such as the US by state, so a company there must give its region.</summary>
    public static bool NeedsRegion(string? country, SalesTaxRulesService rules) => rules.For(country) is { } file && NeedsRegion(file);

    private static bool NeedsRegion(SalesTaxRules file) =>
        file.Codes.Any(c => !string.IsNullOrEmpty(c.Region))
        && !file.Codes.Any(c => c.IsDefault && c.ForSales && string.IsNullOrEmpty(c.Region));

    /// <summary>Whether the company is in such a country without naming a real region, so nothing can be suggested or dated for it yet.</summary>
    public static bool MissingRegion(CompanyInfo company, SalesTaxRulesService rules) =>
        NeedsRegion(company.Country, rules) && RegionCodes.Known(company.Country, company.ProvinceState) == null;

    /// <summary>The company's region when its country's rules need one and hold no agency for it though it has a sales tax, such as Nevada, so its own sales are the owner's to check; otherwise null.</summary>
    public static string? UncheckedRegion(CompanyInfo company, SalesTaxRulesService rules) =>
        rules.For(company.Country) is { } file && RegionCodes.Known(company.Country, company.ProvinceState) is { } region && ByRegion(file, region)
        && IsUnchecked(file, region)
            ? region
            : null;

    // A territory with its own tax, such as Ceuta, has its sales taxed by region even where the rest of the country is not.
    private static bool ByRegion(SalesTaxRules file, string? region) => NeedsRegion(file) || TaxCodeChooser.InOtherTerritory(file, region);

    /// <summary>Whether the region has a sales tax but the file holds no agency of its own for it.</summary>
    public static bool IsUnchecked(SalesTaxRules file, string? region) =>
        region != null
        && !(Same(file.Country, "US") && UsStatesWithoutSalesTax.Contains(region))
        && !file.Agencies.Any(a => !a.Optional && Same(a.Region, region));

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
