using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services.Nonprofit.CountryRules;

namespace ArgoBooks.Core.Services.Nonprofit;

/// <summary>Finds the rules a nonprofit follows from its country, with the general rules for every country that has none of its own.</summary>
public static class NonprofitCountries
{
    public static readonly NonprofitRules General = new GeneralNonprofitRules();

    // Each country sits on its own line between blank lines, so countries added on separate branches merge without conflicts.
    private static readonly Dictionary<string, NonprofitRules> ByCode = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CA"] = new CanadaNonprofitRules(),

        ["US"] = new UnitedStatesNonprofitRules(),

        ["GB"] = new UnitedKingdomNonprofitRules(),

        ["AU"] = new AustraliaNonprofitRules(),

        ["NZ"] = new NewZealandNonprofitRules(),

        ["IE"] = General,

        ["IN"] = General,

        ["FR"] = General,

        ["DE"] = General,

        ["ES"] = General,

        ["MX"] = General,

        ["ZA"] = General,
    };

    /// <summary>The rules for a country, given as its name or ISO code.</summary>
    public static NonprofitRules For(string? country) =>
        Countries.Find(country)?.Code is { } code && ByCode.TryGetValue(code, out var rules) ? rules : General;

    public static NonprofitRules For(CompanySettings? settings) => For(settings?.Company.Country);

    public static NonprofitRules For(CompanyData? data) => For(data?.Settings);
}
