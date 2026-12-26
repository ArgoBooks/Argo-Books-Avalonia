using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;

namespace ArgoBooks.Core.Models.Mileage;

/// <summary>
/// The business mileage rates the tax authorities publish, delivered as data like the CCA rates (docs/MileageRateUpdates.md).
/// </summary>
public class MileageRateFile
{
    /// <summary>Raised by one with every change, so the app only replaces its copy with a newer one.</summary>
    [JsonPropertyName("revision")]
    public int Revision { get; set; }

    /// <summary>When the figures were last checked against CRA and the IRS.</summary>
    [JsonPropertyName("reviewedOn")]
    public string? ReviewedOn { get; set; }

    [JsonPropertyName("canada")]
    public List<CanadaMileageRate> Canada { get; set; } = [];

    [JsonPropertyName("unitedStates")]
    public List<UsMileageRate> UnitedStates { get; set; } = [];

    /// <summary>The other countries whose tax authority publishes a rate, kept apart so older versions of the app still read the file.</summary>
    [JsonPropertyName("countries")]
    public List<CountryMileageRates> Countries { get; set; } = [];

    [JsonPropertyName("sources")]
    public List<string> Sources { get; set; } = [];

    /// <summary>The published rates for a country other than Canada and the United States, or null when it has none.</summary>
    public CountryMileageRates? CountryRates(string? country) =>
        Data.Countries.Find(country)?.Code is { } code
            ? (Countries ?? []).FirstOrDefault(c => string.Equals(c.Country, code, StringComparison.OrdinalIgnoreCase))
            : null;

    public CanadaMileageRate? CanadaRateOn(DateTime date) =>
        Canada.FirstOrDefault(p => date.Date >= p.From.Date && date.Date <= p.To.Date);

    public decimal? UsRateOn(DateTime date) =>
        UnitedStates.FirstOrDefault(p => date.Date >= p.From.Date && date.Date <= p.To.Date)?.Rate;
}

/// <summary>CRA's automobile allowance for a period, in Canadian dollars per kilometre.</summary>
public class CanadaMileageRate
{
    [JsonPropertyName("from")]
    public DateTime From { get; set; }

    [JsonPropertyName("to")]
    public DateTime To { get; set; }

    /// <summary>The rate for the kilometres up to <see cref="TierLimit"/> in the year.</summary>
    [JsonPropertyName("firstTier")]
    public decimal FirstTier { get; set; }

    [JsonPropertyName("afterTier")]
    public decimal AfterTier { get; set; }

    [JsonPropertyName("tierLimit")]
    public decimal TierLimit { get; set; }

    /// <summary>What Yukon, the Northwest Territories and Nunavut add to both rates.</summary>
    [JsonPropertyName("territoryExtra")]
    public decimal TerritoryExtra { get; set; }
}

/// <summary>The IRS business standard mileage rate for a period, in US dollars per mile.</summary>
public class UsMileageRate
{
    [JsonPropertyName("from")]
    public DateTime From { get; set; }

    [JsonPropertyName("to")]
    public DateTime To { get; set; }

    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }
}

/// <summary>One country's published rates, in its own currency per kilometre or per mile.</summary>
public class CountryMileageRates
{
    public const string Kilometres = "km";
    public const string Miles = "miles";

    /// <summary>The two-letter country code.</summary>
    [JsonPropertyName("country")]
    public string Country { get; set; } = string.Empty;

    [JsonPropertyName("unit")]
    public string Unit { get; set; } = Kilometres;

    /// <summary>The month and day, as MM-dd, that the tax year the tier limit counts in starts on.</summary>
    [JsonPropertyName("yearStart")]
    public string YearStart { get; set; } = "01-01";

    [JsonPropertyName("periods")]
    public List<TieredMileageRate> Periods { get; set; } = [];

    /// <summary>Whether the tier limit counts each car's distance apart, as Australia's 5,000 km and New Zealand's 14,000 km do.</summary>
    [JsonPropertyName("tierPerCar")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool TierPerCar { get; set; }

    /// <summary>Whether the tier limit counts all of a car's travel, private driving included, as New Zealand's does, which the app cannot see.</summary>
    [JsonPropertyName("tierCountsAllTravel")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool TierCountsAllTravel { get; set; }

    public DistanceUnit DistanceUnit => Unit == Miles ? DistanceUnit.Miles : DistanceUnit.Kilometres;

    /// <summary>Whether the rate depends on the car's fuel, as New Zealand's does.</summary>
    public bool DependsOnFuel => (Periods ?? []).Any(p => p.Fuel != null);

    /// <summary>The month and day the tax year starts on, or null when <see cref="YearStart"/> isn't a real day.</summary>
    public (int Month, int Day)? YearStartParts() =>
        DateTime.TryParseExact("2001-" + YearStart, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? (day.Month, day.Day)
            : null;

    /// <summary>The first day of the tax year that a trip on that day falls in.</summary>
    public DateTime TaxYearStartOn(DateTime date)
    {
        var (month, day) = YearStartParts() ?? (1, 1);
        var start = new DateTime(date.Year, month, day);
        return date.Date >= start ? start : start.AddYears(-1);
    }

    /// <summary>The rate for a trip on that day in a car with that fuel, falling back to petrol, or null when there is none.</summary>
    public TieredMileageRate? RateOn(DateTime date, CarFuel? fuel)
    {
        var current = (Periods ?? []).Where(p => date.Date >= p.From.Date && date.Date <= p.To.Date).ToList();
        var wanted = (fuel ?? CarFuel.Petrol).ToString();
        return current.FirstOrDefault(p => string.Equals(p.Fuel, wanted, StringComparison.OrdinalIgnoreCase))
               ?? current.FirstOrDefault(p => p.Fuel == null)
               ?? current.FirstOrDefault(p => string.Equals(p.Fuel, nameof(CarFuel.Petrol), StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>A published rate for a period: one rate for every distance, or a rate up to a yearly limit and another after it.</summary>
public class TieredMileageRate
{
    [JsonPropertyName("from")]
    public DateTime From { get; set; }

    [JsonPropertyName("to")]
    public DateTime To { get; set; }

    /// <summary>The fuel the rate is for (petrol, diesel, hybrid or electric), or null when it is for every car.</summary>
    [JsonPropertyName("fuel")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Fuel { get; set; }

    /// <summary>The rate for every distance, when there is no limit.</summary>
    [JsonPropertyName("rate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Rate { get; set; }

    [JsonPropertyName("firstTier")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? FirstTier { get; set; }

    /// <summary>The rate past the limit, which is 0 where the authority's rate stops at the limit, as Australia's does at 5,000 km.</summary>
    [JsonPropertyName("afterTier")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? AfterTier { get; set; }

    /// <summary>The distance in a tax year paid at <see cref="FirstTier"/>.</summary>
    [JsonPropertyName("tierLimit")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? TierLimit { get; set; }

    /// <summary>What a trip of <paramref name="distance"/> is paid when <paramref name="before"/> was already driven that tax year.</summary>
    public decimal Amount(decimal before, decimal distance)
    {
        if (Rate is { } flat)
            return distance * flat;
        var first = Math.Clamp((TierLimit ?? 0m) - before, 0m, distance);
        return first * (FirstTier ?? 0m) + (distance - first) * (AfterTier ?? 0m);
    }
}
