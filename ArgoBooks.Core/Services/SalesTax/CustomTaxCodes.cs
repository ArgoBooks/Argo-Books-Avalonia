using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.Payroll.Us;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>The part a new custom code starts with; Percent is null when there is no rate to start from.</summary>
public record CustomPartStart(string AgencyId, string Name, decimal? Percent);

/// <summary>One part typed into the add-a-code form, with the percent and claimable share as percentages.</summary>
public record CustomPartInput(string AgencyId, string Name, decimal Percent, decimal ClaimablePercent);

/// <summary>Makes the tax codes a company adds itself, such as a US city's combined rate.</summary>
public static class CustomTaxCodes
{
    private const string UnitedStates = "US";

    /// <summary>A US company starts from its state's own agency and base rate, so each city's combined rate is a code owed to that state; any other company starts from its home registration.</summary>
    public static CustomPartStart StartingPart(CompanyData data, SalesTaxRulesService rules, DateTime date)
    {
        SupplyPlace home = BlocDistanceSales.HomePlace(data, rules);
        SalesTaxRules? file = rules.For(home.Country);
        if (string.Equals(home.Country, UnitedStates, StringComparison.OrdinalIgnoreCase) && UsStates.CodeOf(home.Region) is { } state)
        {
            // A state the US file holds no agency for, as in a downloaded file missing one, files with the owner's own agency.
            string agency = file?.Agencies.FirstOrDefault(a => !a.Optional && string.Equals(a.Region, state, StringComparison.OrdinalIgnoreCase))?.Id
                            ?? (file == null ? "us-" + state.ToLowerInvariant() : TaxCodeCatalog.CustomPrefix + UnitedStates);
            TaxPartRule? part = file?.Parts.FirstOrDefault(p => p.AgencyId == agency);
            return new CustomPartStart(agency, part?.Name ?? "Sales tax", part?.PercentOn(date));
        }

        IReadOnlyList<TaxRegistration> registrations = SalesTaxRegistrations.Of(data);
        TaxRegistration? registration = registrations.FirstOrDefault(r => r.IsHome && !r.IsOss)
                                        ?? registrations.FirstOrDefault(r => !r.IsOss && string.Equals(r.Country, home.Country, StringComparison.OrdinalIgnoreCase))
                                        ?? registrations.FirstOrDefault(r => !r.IsOss);
        return new CustomPartStart(registration?.AgencyId ?? TaxCodeCatalog.CustomPrefix + home.Country, "Tax", null);
    }

    /// <summary>The country a part owed to the agency is charged in.</summary>
    public static string CountryOf(CompanyData data, SalesTaxRulesService rules, string agencyId) =>
        (SalesTaxRegistrations.ForAgency(data, agencyId)?.Country
         ?? SalesTaxRegistrations.CountryOf(agencyId)
         ?? BlocDistanceSales.HomePlace(data, rules).Country).ToUpperInvariant();

    /// <summary>Adds a code made of the parts to the company, named with its combined rate so two codes with the same name read apart.</summary>
    public static TaxCode Add(CompanyData data, SalesTaxRulesService rules, string name, IReadOnlyList<CustomPartInput> parts)
    {
        string agencyId = parts.Count > 0 ? parts[0].AgencyId : TaxCodeCatalog.CustomPrefix + BlocDistanceSales.HomePlace(data, rules).Country;
        string country = CountryOf(data, rules, agencyId);
        decimal total = parts.Sum(p => p.Percent);
        string rate = TaxCodeNames.Percent(total);
        string trimmed = name.Trim();

        var code = new TaxCode
        {
            Id = TaxCodeCatalog.CustomPrefix + Guid.NewGuid().ToString("N"),
            Name = trimmed.EndsWith(rate, StringComparison.Ordinal) ? trimmed : $"{trimmed} {rate}",
            Treatment = total == 0 ? TaxTreatment.ZeroRated : TaxTreatment.Standard,
            Country = country,
            Region = RegionOf(rules, country, agencyId) ?? OwnAgencyRegion(data, rules, country, agencyId),
            Parts = parts.Select(p => new TaxCodePart
            {
                Id = TaxCodePart.NewId(),
                AgencyId = p.AgencyId,
                Name = p.Name.Trim(),
                Percent = p.Percent,
                ClaimableShare = p.ClaimablePercent / 100m
            }).ToList()
        };
        data.TaxCodes.Add(code);
        return code;
    }

    // The owner's own agency in a state the file holds no agency for stands for that state, so its codes are the state's.
    private static string? OwnAgencyRegion(CompanyData data, SalesTaxRulesService rules, string country, string agencyId) =>
        agencyId == TaxCodeCatalog.CustomPrefix + country
        && string.Equals(BlocDistanceSales.HomePlace(data, rules).Country, country, StringComparison.OrdinalIgnoreCase)
            ? RegistrationSuggestions.UncheckedRegion(data.Settings.Company, rules)
            : null;

    // The chooser offers a code made for a region only to sales in that region, so a code owed to a state agency is that state's.
    private static string? RegionOf(SalesTaxRulesService rules, string country, string agencyId)
    {
        if (rules.For(country)?.Agency(agencyId)?.Region is { } region)
        {
            return region;
        }

        return string.Equals(country, UnitedStates, StringComparison.OrdinalIgnoreCase) && agencyId.StartsWith("us-", StringComparison.Ordinal)
            ? UsStates.CodeOf(agencyId[3..])
            : null;
    }
}
