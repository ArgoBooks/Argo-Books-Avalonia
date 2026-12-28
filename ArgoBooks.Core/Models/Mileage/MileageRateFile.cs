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

    /// <summary>The countries whose rate depends on the car's size and the distance driven in the year, under their own key so older versions of the app, which would refuse them, never see them.</summary>
    [JsonPropertyName("bandedCountries")]
    public List<BandedMileageRates> BandedCountries { get; set; } = [];

    [JsonPropertyName("sources")]
    public List<string> Sources { get; set; } = [];

    /// <summary>The published rates for a country other than Canada and the United States, or null when it has none.</summary>
    public CountryMileageRates? CountryRates(string? country) =>
        Data.Countries.Find(country)?.Code is { } code
            ? (Countries ?? []).FirstOrDefault(c => string.Equals(c.Country, code, StringComparison.OrdinalIgnoreCase))
            : null;

    /// <summary>The banded rates for a country, such as Ireland's or France's, or null when it has none.</summary>
    public BandedMileageRates? BandedRates(string? country) =>
        Data.Countries.Find(country)?.Code is { } code
            ? (BandedCountries ?? []).FirstOrDefault(c => string.Equals(c.Country, code, StringComparison.OrdinalIgnoreCase))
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

/// <summary>What every country's published rates share: the country, the unit, and the tax year the distance counts in.</summary>
public abstract class PublishedMileageRates
{
    public const string Kilometres = "km";
    public const string Miles = "miles";

    /// <summary>The two-letter country code.</summary>
    [JsonPropertyName("country")]
    public string Country { get; set; } = string.Empty;

    [JsonPropertyName("unit")]
    public string Unit { get; set; } = Kilometres;

    /// <summary>The month and day, as MM-dd, that the tax year the distance counts in starts on.</summary>
    [JsonPropertyName("yearStart")]
    public string YearStart { get; set; } = "01-01";

    /// <summary>Whether the distance counts each car apart, as Australia's 5,000 km and France's scale do, rather than each person.</summary>
    [JsonPropertyName("tierPerCar")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool TierPerCar { get; set; }

    public DistanceUnit DistanceUnit => Unit == Miles ? DistanceUnit.Miles : DistanceUnit.Kilometres;

    /// <summary>Whether the rate depends on the car's fuel, so the car form asks for it.</summary>
    public abstract bool DependsOnFuel { get; }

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
}

/// <summary>One country's published rates, in its own currency per kilometre or per mile.</summary>
public class CountryMileageRates : PublishedMileageRates
{
    [JsonPropertyName("periods")]
    public List<TieredMileageRate> Periods { get; set; } = [];

    /// <summary>Whether the tier limit counts all of a car's travel, private driving included, as New Zealand's does, which the app cannot see.</summary>
    [JsonPropertyName("tierCountsAllTravel")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool TierCountsAllTravel { get; set; }

    /// <summary>Whether the rate depends on the car's fuel, as New Zealand's does.</summary>
    public override bool DependsOnFuel => (Periods ?? []).Any(p => p.Fuel != null);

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

/// <summary>
/// A country whose rate depends on the car's size and on how far it has been driven in the year: Ireland's civil service rates and Poland's maximum rates by engine size, and France's barème kilométrique by fiscal horsepower.
/// </summary>
public class BandedMileageRates : PublishedMileageRates
{
    public const string EngineSize = "engineSize";
    public const string FiscalHorsepower = "fiscalHorsepower";

    /// <summary>Each kilometre is paid at the rate of the band it falls in, as Ireland's are.</summary>
    public const string Marginal = "marginal";

    /// <summary>The band the year's total falls in prices the whole year as total times rate plus a fixed amount, as France's scale does.</summary>
    public const string YearTotal = "yearTotal";

    /// <summary>What the car's size is measured by: <see cref="EngineSize"/> or <see cref="FiscalHorsepower"/>.</summary>
    [JsonPropertyName("sizeBy")]
    public string SizeBy { get; set; } = EngineSize;

    /// <summary><see cref="Marginal"/> or <see cref="YearTotal"/>.</summary>
    [JsonPropertyName("method")]
    public string Method { get; set; } = Marginal;

    /// <summary>The sizes a car can have here, smallest first, as the <see cref="CarSize"/> names.</summary>
    [JsonPropertyName("carSizes")]
    public List<string> CarSizes { get; set; } = [];

    /// <summary>The size a car with none set is paid as.</summary>
    [JsonPropertyName("defaultSize")]
    public string DefaultSize { get; set; } = string.Empty;

    /// <summary>The size every electric car is paid as, whatever its own, as Ireland's middle engine size is.</summary>
    [JsonPropertyName("electricSize")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ElectricSize { get; set; }

    /// <summary>What an electric car's amount is multiplied by, as France's 1.2 is.</summary>
    [JsonPropertyName("electricMultiplier")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? ElectricMultiplier { get; set; }

    /// <summary>Whether the country sets no rate for electric cars, as Poland's sorts cars only by engine size, so their trips take the rate the company types.</summary>
    [JsonPropertyName("noElectricRate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool NoElectricRate { get; set; }

    [JsonPropertyName("periods")]
    public List<BandedMileagePeriod> Periods { get; set; } = [];

    public override bool DependsOnFuel => ElectricSize != null || ElectricMultiplier != null || NoElectricRate;

    [JsonIgnore]
    public IReadOnlyList<CarSize> Sizes =>
        (CarSizes ?? []).Select(ParseSize).OfType<CarSize>().Where(s => SizeGroup(s) == SizeBy).Distinct().ToList();

    /// <summary>What the size measures: <see cref="EngineSize"/> or <see cref="FiscalHorsepower"/>.</summary>
    public static string SizeGroup(CarSize size) => size switch
    {
        CarSize.Cv3OrLess or CarSize.Cv4 or CarSize.Cv5 or CarSize.Cv6 or CarSize.Cv7OrMore => FiscalHorsepower,
        _ => EngineSize
    };

    /// <summary>Whether a trip on that day in a car with that fuel is left to the company's own rate because the country sets none for it.</summary>
    public bool HasNoRateFor(DateTime date, CarFuel? fuel) => NoElectricRate && fuel == CarFuel.Electric && PeriodOn(date) != null;

    public static CarSize? ParseSize(string? size) =>
        Enum.TryParse<CarSize>(size, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed) ? parsed : null;

    /// <summary>The car's own size when it is one this country uses, otherwise <see cref="DefaultSize"/>.</summary>
    public CarSize? SizeOf(CarSize? size) => size is { } own && Sizes.Contains(own) ? own : ParseSize(DefaultSize);

    public BandedMileagePeriod? PeriodOn(DateTime date) =>
        (Periods ?? []).FirstOrDefault(p => date.Date >= p.From.Date && date.Date <= p.To.Date);

    /// <summary>
    /// What a trip of <paramref name="distance"/> on that day is paid when <paramref name="before"/> was already driven that tax year, or null when the country sets no rate for it.
    /// </summary>
    public decimal? Amount(DateTime date, CarSize? size, CarFuel? fuel, decimal before, decimal distance)
    {
        var electric = fuel == CarFuel.Electric;
        if (electric && NoElectricRate)
            return null;
        var wanted = electric && ParseSize(ElectricSize) is { } electricSize ? electricSize : SizeOf(size);
        if (PeriodOn(date)?.BandsFor(wanted) is not { Count: > 0 } bands)
            return null;

        var amount = Method == YearTotal
            ? YearAmount(bands, before + distance) - YearAmount(bands, before)
            : MarginalAmount(bands, before, distance);
        return electric && ElectricMultiplier is { } multiplier ? amount * multiplier : amount;
    }

    private static decimal MarginalAmount(List<DistanceBand> bands, decimal before, decimal distance)
    {
        var amount = 0m;
        var bandStart = 0m;
        foreach (var band in bands)
        {
            var bandEnd = band.UpTo ?? decimal.MaxValue;
            var inBand = Math.Min(before + distance, bandEnd) - Math.Max(before, bandStart);
            if (inBand > 0)
                amount += inBand * band.Rate;
            bandStart = bandEnd;
        }
        return amount;
    }

    // The scale prices a whole year's distance, so a trip is paid what it adds to the year's amount.
    private static decimal YearAmount(List<DistanceBand> bands, decimal total)
    {
        if (total <= 0)
            return 0m;
        var band = bands.FirstOrDefault(b => b.UpTo == null || total <= b.UpTo) ?? bands[^1];
        return total * band.Rate + (band.Fixed ?? 0m);
    }
}

/// <summary>A banded country's rates for a period, as distance bands for each car size.</summary>
public class BandedMileagePeriod
{
    [JsonPropertyName("from")]
    public DateTime From { get; set; }

    [JsonPropertyName("to")]
    public DateTime To { get; set; }

    [JsonPropertyName("sizes")]
    public List<SizeBands> Sizes { get; set; } = [];

    /// <summary>The bands for that size, else the bands for every car, or null when the period has neither.</summary>
    public List<DistanceBand>? BandsFor(CarSize? size)
    {
        var sizes = Sizes ?? [];
        return (sizes.FirstOrDefault(s => size != null && BandedMileageRates.ParseSize(s.Size) == size)
                ?? sizes.FirstOrDefault(s => s.Size == null))?.Bands;
    }
}

/// <summary>The distance bands for one car size, or for every car when <see cref="Size"/> is null.</summary>
public class SizeBands
{
    [JsonPropertyName("size")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Size { get; set; }

    [JsonPropertyName("bands")]
    public List<DistanceBand> Bands { get; set; } = [];
}

/// <summary>A band of the year's distance, up to <see cref="UpTo"/> or with no end for the last one.</summary>
public class DistanceBand
{
    [JsonPropertyName("upTo")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? UpTo { get; set; }

    /// <summary>The rate per kilometre or mile.</summary>
    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }

    /// <summary>The amount added to the year's total times the rate, for the year-total method only.</summary>
    [JsonPropertyName("fixed")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Fixed { get; set; }
}
