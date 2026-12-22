using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>A place the business sells to without a registration, with the year's sales there and the threshold for registering.</summary>
public record UnregisteredPlace(string Country, string? Region, string Name, decimal Total, string Currency, decimal? Threshold, string? ThresholdText);

/// <summary>Sales owed to places the business isn't registered in, so the owner can see a registration threshold coming.</summary>
public static class UnregisteredSales
{
    /// <summary>
    /// Sales dated in the calendar year at each place without a registration, before tax, in the place's threshold
    /// currency at each sale's date. A place is a region when its country's rules give that region its own threshold.
    /// </summary>
    public static List<UnregisteredPlace> ByPlace(CompanyData data, int year, SalesTaxRulesService? rules = null)
    {
        rules ??= SalesTaxRulesService.Shared;
        SalesTaxRules? home = rules.For(data.Settings.Company.Country);
        IReadOnlyList<TaxRegistration> registrations = SalesTaxRegistrations.Of(data);

        var places = new Dictionary<(string Country, string? Region), Place>();
        foreach (Revenue sale in data.Revenues.Where(r => r.Date.Year == year && r.SupplyPlace is { Country.Length: > 0 }))
        {
            string country = sale.SupplyPlace!.Country.ToUpperInvariant();
            SalesTaxRules? file = rules.For(country);
            string? region = RegionKey(file, country, sale.SupplyPlace.Region);
            if (!places.TryGetValue((country, region), out Place? place))
            {
                place = Describe(data, home, file, rules, registrations, country, region);
                places[(country, region)] = place;
            }

            if (place.Registered)
            {
                continue;
            }

            if (BeforeTax(sale, place.Currency) is { } amount)
            {
                place.Total += amount;
            }
        }

        return places.Values
            .Where(p => !p.Registered)
            .Select(p => new UnregisteredPlace(p.Country, p.Region, p.Name, TaxPartMath.Round(p.Total), p.Currency, p.Threshold?.Amount,
                string.IsNullOrEmpty(p.Threshold?.Text) ? null : p.Threshold.Text))
            .OrderBy(p => p.Name, StringComparer.CurrentCulture)
            .ToList();
    }

    // A region is a place of its own only when the rules give it its own threshold, as Quebec and BC have.
    private static string? RegionKey(SalesTaxRules? file, string country, string? region)
    {
        string? code = RegionCodes.Normalize(country, region);
        return code != null && file?.Thresholds.Any(t => Same(t.Region, code)) == true ? code : null;
    }

    private static Place Describe(CompanyData data, SalesTaxRules? home, SalesTaxRules? file, SalesTaxRulesService rules,
        IReadOnlyList<TaxRegistration> registrations, string country, string? region)
    {
        string? member = home?.MemberOf;
        bool inBloc = member != null && file?.MemberOf == member && !Same(home!.Country, country);

        // A seller in another member country registers once its sales across the bloc pass the bloc's threshold.
        ThresholdRule? threshold = inBloc && rules.Bloc(member!)?.Bloc is { } bloc
            ? new ThresholdRule { Amount = bloc.DistanceSalesThreshold, Currency = bloc.ThresholdCurrency }
            : file?.Thresholds.FirstOrDefault(t => region != null ? Same(t.Region, region) : t.Region == null);

        bool registered = (inBloc && registrations.Any(r => r.IsOss))
                          || (threshold?.AgencyId is { } agencyId
                              ? Covers(registrations, home, file, data, agencyId)
                              : registrations.Any(r => !r.IsOss && Same(r.Country, country)));

        string name = region != null
            ? RegionCodes.NameOf(country, region)
            : Countries.Find(country)?.Name ?? file?.Name ?? country;
        string currency = threshold?.Currency is { Length: > 0 } thresholdCurrency
            ? thresholdCurrency
            : file?.Currency is { Length: > 0 } fileCurrency ? fileCurrency : data.Settings.Localization.Currency;
        return new Place(country, region, name, currency, threshold, registered);
    }

    /// <summary>
    /// Whether the business files for the threshold's agency, directly or through the agency its home region sends
    /// those parts to, as a Quebec business files GST with Revenu Québec rather than the CRA.
    /// </summary>
    private static bool Covers(IReadOnlyList<TaxRegistration> registrations, SalesTaxRules? home, SalesTaxRules? file, CompanyData data, string agencyId)
    {
        if (registrations.Any(r => !r.IsOss && r.AgencyId == agencyId))
        {
            return true;
        }

        if (file == null || home?.Country != file.Country)
        {
            return false;
        }

        string? homeRegion = RegionCodes.Normalize(data.Settings.Company.Country, data.Settings.Company.ProvinceState);
        return file.Parts
            .Where(p => p.AgencyId == agencyId)
            .Select(p => TaxCodeCatalog.AgencyOf(p, homeRegion))
            .Any(owedTo => registrations.Any(r => !r.IsOss && r.AgencyId == owedTo));
    }

    /// <summary>The sale before tax in the currency, or null while its rate is missing.</summary>
    private static decimal? BeforeTax(Revenue sale, string currency)
    {
        if (string.Equals(sale.OriginalCurrency, currency, StringComparison.OrdinalIgnoreCase))
        {
            return sale.Total - sale.TaxAmount;
        }

        if (sale.IsPendingConversion)
        {
            return null;
        }

        decimal usd = sale.EffectiveTotalUSD - sale.EffectiveTaxAmountUSD;
        if (UsdConversion.IsUsd(currency))
        {
            return usd;
        }

        decimal rate = ExchangeRateService.Instance?.GetExchangeRate("USD", currency, sale.Date.Date) ?? -1m;
        return rate > 0 ? usd * rate : null;
    }

    private static bool Same(string? a, string? b) =>
        a != null && b != null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private sealed class Place(string country, string? region, string name, string currency, ThresholdRule? threshold, bool registered)
    {
        public string Country { get; } = country;
        public string? Region { get; } = region;
        public string Name { get; } = name;
        public string Currency { get; } = currency;
        public ThresholdRule? Threshold { get; } = threshold;
        public bool Registered { get; } = registered;
        public decimal Total { get; set; }
    }
}
