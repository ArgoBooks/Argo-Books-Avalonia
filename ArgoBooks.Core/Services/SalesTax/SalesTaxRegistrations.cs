using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>The agencies a company is registered with, and what their rules files say about each.</summary>
public static class SalesTaxRegistrations
{
    public static IReadOnlyList<TaxRegistration> Of(CompanyData data) => data.Settings.Company.SalesTaxRegistrations;

    public static TaxRegistration? ForAgency(CompanyData data, string agencyId) =>
        Of(data).FirstOrDefault(r => r.AgencyId == agencyId);

    /// <summary>The currency the agency is paid in, the home country's for a One Stop Shop registration, or the company's own for a custom agency or one the agency also takes.</summary>
    public static string CurrencyOf(CompanyData data, TaxRegistration reg, SalesTaxRulesService? rules = null)
    {
        SalesTaxRules? file = RulesOf(reg, rules);
        TaxAgencyRule? agency = reg.IsOss ? null : file?.Agency(reg.AgencyId);
        string companyCurrency = data.Settings.Localization.Currency;
        if (agency?.PaidInCurrencies?.Contains(companyCurrency, StringComparer.OrdinalIgnoreCase) == true)
        {
            return companyCurrency;
        }

        string? currency = reg.IsOss ? file?.Currency : agency?.Currency;
        return string.IsNullOrEmpty(currency) ? companyCurrency : currency;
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

    /// <summary>The business's registration numbers as a document prints them, such as "Canada Revenue Agency: 123456789RT0001" or the agency's own format, each number once.</summary>
    public static List<string> NumberLines(CompanyData data, SalesTaxRulesService? rules = null) =>
        Of(data)
            .Where(r => !string.IsNullOrWhiteSpace(r.Number))
            .DistinctBy(r => r.Number!.Trim())
            .Select(r => NumberLine(data, r, rules))
            .ToList();

    /// <summary>Whether a number typed for the agency fails the agency's usual format, so the person can check it before it prints on every invoice.</summary>
    public static bool NumberLooksWrong(TaxAgencyRule? agency, string? number)
    {
        if (agency?.NumberPattern is not { Length: > 0 } pattern || string.IsNullOrWhiteSpace(number))
        {
            return false;
        }

        string compact = string.Concat(number.Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();
        return !Regex.IsMatch(compact, pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    }

    private static string NumberLine(CompanyData data, TaxRegistration reg, SalesTaxRulesService? rules)
    {
        string number = reg.Number!.Trim();
        string? businessType = data.Settings.Company.BusinessType;
        NumberFormatRule? format = reg.IsOss
            ? null
            : RulesOf(reg, rules)?.Agency(reg.AgencyId)?.NumberFormats?
                .FirstOrDefault(f => f.BusinessTypes == null || f.BusinessTypes.Any(t => BusinessTypes.Is(businessType, t)));
        return format?.Format.Contains(NumberFormatRule.Placeholder, StringComparison.Ordinal) == true
            ? Formatted(format, number)
            : $"{AgencyName(data, reg.AgencyId, rules)}: {number}";
    }

    /// <summary>A number in the words of a format, such as "Org.nr. {number} MVA".</summary>
    public static string Formatted(NumberFormatRule format, string number)
    {
        int at = format.Format.IndexOf(NumberFormatRule.Placeholder, StringComparison.Ordinal);
        string before = format.Format[..at];
        string after = format.Format[(at + NumberFormatRule.Placeholder.Length)..];

        // A number typed with its label already, such as "CHE-123.456.789 MWST", keeps the label once.
        if (before.Trim().Length > 0 && number.StartsWith(before.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            before = string.Empty;
        }

        if (after.Trim().Length > 0 && number.EndsWith(after.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            after = string.Empty;
        }

        return before + number + after;
    }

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
