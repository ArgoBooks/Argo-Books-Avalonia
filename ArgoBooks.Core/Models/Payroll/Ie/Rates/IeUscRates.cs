namespace ArgoBooks.Core.Models.Payroll.Ie.Rates;

/// <summary>The year's Universal Social Charge bands and limits; pay runs use the RPN's bands, so these are for checks, help text and week 53.</summary>
public sealed class IeUscRates
{
    /// <summary>The ordinary yearly bands in rising order, the last one open.</summary>
    [JsonPropertyName("bands")]
    public List<IeUscBand> Bands { get; set; } = [];

    /// <summary>Total income up to and including this a year pays no USC; above it, USC is due on all of it.</summary>
    [JsonPropertyName("exemptionLimit")]
    public decimal ExemptionLimit { get; set; }

    /// <summary>The most total income a year at which someone 70 or over, or with a full medical card, pays the reduced bands.</summary>
    [JsonPropertyName("reducedRateLimit")]
    public decimal ReducedRateLimit { get; set; }

    /// <summary>The reduced yearly bands in rising order, the last one open.</summary>
    [JsonPropertyName("reducedBands")]
    public List<IeUscBand> ReducedBands { get; set; } = [];

    /// <summary>The flat rate on all pay under emergency tax; 8 means 8%.</summary>
    [JsonPropertyName("emergencyPercent")]
    public decimal EmergencyPercent { get; set; }

    [JsonPropertyName("sources")]
    public List<IeSource> Sources { get; set; } = [];
}

/// <summary>A USC rate on yearly income up to a limit.</summary>
public sealed class IeUscBand
{
    /// <summary>The yearly income the band ends at; null for the last band.</summary>
    [JsonPropertyName("upTo")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? UpTo { get; set; }

    /// <summary>0.5 means 0.5%.</summary>
    [JsonPropertyName("ratePercent")]
    public decimal RatePercent { get; set; }
}
