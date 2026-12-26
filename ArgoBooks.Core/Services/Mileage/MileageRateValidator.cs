using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Mileage;

namespace ArgoBooks.Core.Services.Mileage;

/// <summary>
/// Checks a mileage rate file before the app uses it, the same check whether it was built into the app or downloaded.
/// </summary>
public static class MileageRateValidator
{
    private const decimal MaxRate = 5m;
    private const decimal MaxTierLimit = 100_000m;

    // Other countries' rates are in their own currencies, so the cap allows for a krone or a koruna as well as a pound.
    private const decimal MaxCountryRate = 100m;

    private static readonly string[] Fuels = Enum.GetNames<Models.Mileage.CarFuel>();

    /// <summary>Everything wrong with the file, or an empty list when it is fit to use.</summary>
    public static List<string> Validate(MileageRateFile file)
    {
        var problems = new List<string>();
        // A download can say "canada": null, which deserializes to a null list.
        var canada = file.Canada ?? [];
        var unitedStates = file.UnitedStates ?? [];

        if (file.Revision < 1)
            problems.Add("The revision must be 1 or more.");

        if (canada.Count == 0)
            problems.Add("There are no Canadian rates.");
        if (unitedStates.Count == 0)
            problems.Add("There are no US rates.");

        // The caps sit far above any real rate, so only a typo such as 73 for 0.73 trips them before it reaches every user.
        foreach (var rate in canada)
        {
            if (rate.FirstTier <= 0 || rate.AfterTier <= 0)
                problems.Add($"The Canadian rate starting {rate.From:yyyy-MM-dd} has a rate that is not above 0.");
            if (rate.FirstTier > MaxRate || rate.AfterTier > MaxRate)
                problems.Add($"The Canadian rate starting {rate.From:yyyy-MM-dd} has a rate above 5.");
            if (rate.TierLimit <= 0)
                problems.Add($"The Canadian rate starting {rate.From:yyyy-MM-dd} has a tier limit that is not above 0.");
            if (rate.TierLimit > MaxTierLimit)
                problems.Add($"The Canadian rate starting {rate.From:yyyy-MM-dd} has a tier limit above 100,000.");
            if (rate.TerritoryExtra < 0)
                problems.Add($"The Canadian rate starting {rate.From:yyyy-MM-dd} has a negative territory amount.");
            if (rate.TerritoryExtra > MaxRate)
                problems.Add($"The Canadian rate starting {rate.From:yyyy-MM-dd} has a territory amount above 5.");
            if (rate.To < rate.From)
                problems.Add($"The Canadian rate starting {rate.From:yyyy-MM-dd} ends before it starts.");
        }

        foreach (var rate in unitedStates)
        {
            if (rate.Rate <= 0)
                problems.Add($"The US rate starting {rate.From:yyyy-MM-dd} is not above 0.");
            if (rate.Rate > MaxRate)
                problems.Add($"The US rate starting {rate.From:yyyy-MM-dd} is above 5.");
            if (rate.To < rate.From)
                problems.Add($"The US rate starting {rate.From:yyyy-MM-dd} ends before it starts.");
        }

        if (Overlaps(canada.Select(r => (r.From, r.To)).ToList()))
            problems.Add("Canadian rates have dates that overlap.");
        if (Overlaps(unitedStates.Select(r => (r.From, r.To)).ToList()))
            problems.Add("US rates have dates that overlap.");

        var countries = file.Countries ?? [];
        foreach (var country in countries)
            CheckCountry(country, problems);
        foreach (var repeated in countries.GroupBy(c => c.Country).Where(g => g.Count() > 1))
            problems.Add($"{repeated.Key} has more than one list of rates.");

        return problems;
    }

    private static void CheckCountry(CountryMileageRates country, List<string> problems)
    {
        var code = country.Country ?? string.Empty;
        if (Countries.Find(code)?.Code != code)
            problems.Add($"\"{code}\" is not a two-letter country code.");
        if (country.Unit is not (CountryMileageRates.Kilometres or CountryMileageRates.Miles))
            problems.Add($"{code} has a unit that is neither km nor miles.");
        if (country.YearStartParts() == null)
            problems.Add($"{code} has a tax year start that is not a day of the year (MM-dd).");

        var periods = country.Periods ?? [];
        if (periods.Count == 0)
            problems.Add($"{code} has no rates.");

        foreach (var rate in periods)
        {
            var name = $"The {code} rate starting {rate.From:yyyy-MM-dd}";
            if (rate.To < rate.From)
                problems.Add($"{name} ends before it starts.");
            if (rate.Fuel != null && !Fuels.Contains(rate.Fuel, StringComparer.OrdinalIgnoreCase))
                problems.Add($"{name} is for a fuel other than petrol, diesel, hybrid or electric.");

            var tiered = rate.FirstTier != null || rate.AfterTier != null || rate.TierLimit != null;
            if (rate.Rate != null && tiered)
                problems.Add($"{name} has both one rate and tiers.");
            else if (rate.Rate is { } flat)
            {
                if (flat <= 0 || flat > MaxCountryRate)
                    problems.Add($"{name} has a rate that is not above 0 and at most 100.");
            }
            else if (rate.FirstTier is not { } first || rate.AfterTier is not { } after || rate.TierLimit is not { } limit)
                problems.Add($"{name} needs a rate, or a first tier, an after tier and a tier limit.");
            else
            {
                if (first <= 0 || first > MaxCountryRate)
                    problems.Add($"{name} has a first tier that is not above 0 and at most 100.");
                if (after < 0 || after > MaxCountryRate)
                    problems.Add($"{name} has an after tier that is negative or above 100.");
                if (limit <= 0 || limit > MaxTierLimit)
                    problems.Add($"{name} has a tier limit that is not above 0 and at most 100,000.");
            }
        }

        foreach (var fuel in periods.Select(p => p.Fuel?.ToLowerInvariant()).Distinct())
        {
            // A rate for every car overlaps a rate for one fuel as much as two rates for that fuel do.
            var ranges = periods.Where(p => p.Fuel == null || p.Fuel.ToLowerInvariant() == fuel).Select(p => (p.From, p.To)).ToList();
            if (Overlaps(ranges))
            {
                problems.Add($"{code} has rates with dates that overlap.");
                break;
            }
        }
    }

    private static bool Overlaps(List<(DateTime From, DateTime To)> ranges)
    {
        var ordered = ranges.OrderBy(r => r.From).ToList();
        for (var i = 1; i < ordered.Count; i++)
        {
            if (ordered[i].From <= ordered[i - 1].To)
                return true;
        }
        return false;
    }
}
