namespace ArgoBooks.Core.Models.Mileage;

/// <summary>
/// The business mileage rates for Canada and the United States, delivered as data like the CCA rates (docs/MileageRateUpdates.md).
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

    [JsonPropertyName("sources")]
    public List<string> Sources { get; set; } = [];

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
