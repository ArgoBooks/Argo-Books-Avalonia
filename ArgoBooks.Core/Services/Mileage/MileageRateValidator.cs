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

    private const decimal MaxFixedAmount = 1_000_000m;
    private const decimal MaxElectricMultiplier = 2m;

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
        var banded = file.BandedCountries ?? [];
        foreach (var country in banded)
            CheckBandedCountry(country, problems);
        foreach (var repeated in countries.Select(c => c.Country).Concat(banded.Select(c => c.Country)).GroupBy(c => c).Where(g => g.Count() > 1))
            problems.Add($"{repeated.Key} has more than one list of rates.");

        return problems;
    }

    private static void CheckCommon(PublishedMileageRates country, List<string> problems)
    {
        var code = country.Country ?? string.Empty;
        if (Countries.Find(code)?.Code != code)
            problems.Add($"\"{code}\" is not a two-letter country code.");
        if (country.Unit is not (PublishedMileageRates.Kilometres or PublishedMileageRates.Miles))
            problems.Add($"{code} has a unit that is neither km nor miles.");
        if (country.YearStartParts() == null)
            problems.Add($"{code} has a tax year start that is not a day of the year (MM-dd).");
    }

    private static void CheckBandedCountry(BandedMileageRates country, List<string> problems)
    {
        CheckCommon(country, problems);
        var code = country.Country ?? string.Empty;

        if (country.SizeBy is not (BandedMileageRates.EngineSize or BandedMileageRates.FiscalHorsepower))
            problems.Add($"{code} measures car size by something other than engineSize or fiscalHorsepower.");
        var carSizes = country.CarSizes ?? [];
        if (carSizes.Count == 0)
            problems.Add($"{code} lists no car sizes.");
        foreach (var size in carSizes.Where(s => BandedMileageRates.ParseSize(s) is not { } parsed || BandedMileageRates.SizeGroup(parsed) != country.SizeBy))
            problems.Add($"{code} lists \"{size}\", which is not a size measured by {country.SizeBy}.");
        if (carSizes.GroupBy(s => BandedMileageRates.ParseSize(s)).Any(g => g.Count() > 1))
            problems.Add($"{code} lists a car size more than once.");
        var sizes = country.Sizes;
        if (country.Method is not (BandedMileageRates.Marginal or BandedMileageRates.YearTotal))
            problems.Add($"{code} has a method that is neither marginal nor yearTotal.");

        bool IsSize(string? size) => BandedMileageRates.ParseSize(size) is { } parsed && sizes.Contains(parsed);
        if (!IsSize(country.DefaultSize))
            problems.Add($"{code} has a default size that is not one of its sizes.");
        if (country.ElectricSize != null && !IsSize(country.ElectricSize))
            problems.Add($"{code} has an electric size that is not one of its sizes.");
        if (country.ElectricMultiplier is { } multiplier && (multiplier <= 0 || multiplier > MaxElectricMultiplier))
            problems.Add($"{code} has an electric multiplier that is not above 0 and at most 2.");
        if (country.NoElectricRate && (country.ElectricSize != null || country.ElectricMultiplier != null))
            problems.Add($"{code} sets no rate for electric cars and a rule for paying them.");

        var periods = country.Periods ?? [];
        if (periods.Count == 0)
            problems.Add($"{code} has no rates.");

        foreach (var period in periods)
        {
            var name = $"The {code} rates starting {period.From:yyyy-MM-dd}";
            if (period.To < period.From)
                problems.Add($"{name} end before they start.");

            var entries = period.Sizes ?? [];
            foreach (var entry in entries.Where(e => e.Size != null && !IsSize(e.Size)))
                problems.Add($"{name} have bands for \"{entry.Size}\", which is not one of {code}'s sizes.");
            if (entries.GroupBy(e => BandedMileageRates.ParseSize(e.Size)).Any(g => g.Count() > 1))
                problems.Add($"{name} have more than one list of bands for a size.");
            // A car of any size must find bands, or its trips would have no rate.
            if (entries.All(e => e.Size != null) && sizes.Any(size => entries.All(e => BandedMileageRates.ParseSize(e.Size) != size)))
                problems.Add($"{name} have no bands for some sizes.");

            foreach (var entry in entries)
                CheckBands(entry.Bands ?? [], country.Method, $"{name} for {entry.Size ?? "every car"}", problems);
        }

        if (Overlaps(periods.Select(p => (p.From, p.To)).ToList()))
            problems.Add($"{code} has rates with dates that overlap.");
    }

    private static void CheckBands(List<DistanceBand> bands, string? method, string name, List<string> problems)
    {
        if (bands.Count == 0)
        {
            problems.Add($"{name} have no bands.");
            return;
        }

        // The last band has no end, so every distance in a year falls in one band.
        for (var i = 0; i < bands.Count; i++)
        {
            var band = bands[i];
            var last = i == bands.Count - 1;
            if (last && band.UpTo != null)
                problems.Add($"{name} end at a distance instead of running on.");
            if (!last && band.UpTo is not > 0)
                problems.Add($"{name} have a band before the last whose end is missing or not above 0.");
            if (!last && band.UpTo > MaxTierLimit)
                problems.Add($"{name} have a band ending above 100,000.");
            if (i > 0 && band.UpTo != null && bands[i - 1].UpTo is { } previous && band.UpTo <= previous)
                problems.Add($"{name} have bands that do not end further on each time.");
            if (band.Rate < 0 || band.Rate > MaxCountryRate)
                problems.Add($"{name} have a rate that is negative or above 100.");
            if (band.Fixed != null && method != BandedMileageRates.YearTotal)
                problems.Add($"{name} have a fixed amount, which only the yearTotal method uses.");
            if (band.Fixed is < 0 or > MaxFixedAmount)
                problems.Add($"{name} have a fixed amount that is negative or above 1,000,000.");
        }

        if (bands[0].Rate <= 0)
            problems.Add($"{name} have a first rate that is not above 0.");
    }

    private static void CheckCountry(CountryMileageRates country, List<string> problems)
    {
        CheckCommon(country, problems);
        var code = country.Country ?? string.Empty;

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
