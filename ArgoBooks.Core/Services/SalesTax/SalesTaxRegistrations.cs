using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>The agencies a company is registered with, and what their rules files say about each.</summary>
public static class SalesTaxRegistrations
{
    public static IReadOnlyList<TaxRegistration> Of(CompanyData data) => data.Settings.Company.SalesTaxRegistrations;

    public static TaxRegistration? ForAgency(CompanyData data, string agencyId) =>
        Of(data).FirstOrDefault(r => r.AgencyId == agencyId);

    /// <summary>The currency the agency is paid in, the home country's for a One Stop Shop registration, or the company's own for a custom agency.</summary>
    public static string CurrencyOf(CompanyData data, TaxRegistration reg, SalesTaxRulesService? rules = null)
    {
        SalesTaxRules? file = RulesOf(reg, rules);
        string? currency = reg.IsOss ? file?.Currency : file?.Agency(reg.AgencyId)?.Currency;
        return string.IsNullOrEmpty(currency) ? data.Settings.Localization.Currency : currency;
    }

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

    /// <summary>The business's registration numbers as a document prints them, such as "Canada Revenue Agency: 123456789RT0001", each number once.</summary>
    public static List<string> NumberLines(CompanyData data, SalesTaxRulesService? rules = null) =>
        Of(data)
            .Where(r => !string.IsNullOrWhiteSpace(r.Number))
            .DistinctBy(r => r.Number!.Trim())
            .Select(r => $"{AgencyName(data, r.AgencyId, rules)}: {r.Number!.Trim()}")
            .ToList();

    /// <summary>The rules file the registration follows, or null for a country Argo Books hasn't checked.</summary>
    public static SalesTaxRules? RulesOf(TaxRegistration reg, SalesTaxRulesService? rules = null) =>
        (rules ?? SalesTaxRulesService.Shared).For(reg.Country);

    /// <summary>The country code an agency id starts with, such as CA for ca-cra, or null for a custom agency.</summary>
    public static string? CountryOf(string agencyId)
    {
        int dash = agencyId.IndexOf('-');
        return dash > 0 ? agencyId[..dash].ToUpperInvariant() : null;
    }
}
