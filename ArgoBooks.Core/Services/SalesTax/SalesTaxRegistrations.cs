using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>The agencies a company is registered with, and what their rules files say about each.</summary>
public static class SalesTaxRegistrations
{
    public static IReadOnlyList<TaxRegistration> Of(CompanyData data) => data.Settings.Company.SalesTaxRegistrations;

    public static TaxRegistration? ForAgency(CompanyData data, string agencyId) =>
        Of(data).FirstOrDefault(r => r.AgencyId == agencyId);

    /// <summary>The currency the agency is paid in, or the company's own for a custom agency.</summary>
    public static string CurrencyOf(CompanyData data, TaxRegistration reg, SalesTaxRulesService? rules = null) =>
        RulesOf(reg, rules)?.Agency(reg.AgencyId)?.Currency is { Length: > 0 } currency
            ? currency
            : data.Settings.Localization.Currency;

    /// <summary>The agency's name from its rules file, or "{Country} tax authority" for a custom agency.</summary>
    public static string AgencyName(CompanyData data, string agencyId, SalesTaxRulesService? rules = null)
    {
        if (agencyId.StartsWith(TaxCodeCatalog.CustomPrefix, StringComparison.Ordinal))
        {
            string code = agencyId[TaxCodeCatalog.CustomPrefix.Length..];
            return $"{Countries.Find(code)?.Name ?? code} tax authority";
        }

        string? country = ForAgency(data, agencyId)?.Country ?? CountryOf(agencyId);
        return (rules ?? SalesTaxRulesService.Shared).For(country)?.Agency(agencyId)?.Name ?? agencyId;
    }

    /// <summary>The rules file the registration follows, or null for a country Argo Books hasn't checked.</summary>
    public static SalesTaxRules? RulesOf(TaxRegistration reg, SalesTaxRulesService? rules = null) =>
        (rules ?? SalesTaxRulesService.Shared).For(reg.Country);

    // Agency ids start with their country's code, such as ca-cra.
    private static string? CountryOf(string agencyId)
    {
        int dash = agencyId.IndexOf('-');
        return dash > 0 ? agencyId[..dash].ToUpperInvariant() : null;
    }
}
