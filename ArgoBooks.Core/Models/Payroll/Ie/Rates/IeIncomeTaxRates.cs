namespace ArgoBooks.Core.Models.Payroll.Ie.Rates;

/// <summary>The year's income tax rates, the cut-off emergency tax uses, and how yearly RPN figures become period figures.</summary>
public sealed class IeIncomeTaxRates
{
    /// <summary>20 means 20%.</summary>
    [JsonPropertyName("standardRatePercent")]
    public decimal StandardRatePercent { get; set; }

    /// <summary>40 means 40%; it is also the rate on all pay under emergency tax after the first periods, or from the start without a PPSN.</summary>
    [JsonPropertyName("higherRatePercent")]
    public decimal HigherRatePercent { get; set; }

    /// <summary>The yearly standard rate cut-off of a single person, which emergency tax with a PPSN shares out over the first periods.</summary>
    [JsonPropertyName("singlePersonCutOff")]
    public decimal SinglePersonCutOff { get; set; }

    /// <summary>For each frequency, how many periods of an employment emergency tax gives one period's share of the single person cut-off.</summary>
    [JsonPropertyName("emergency")]
    public List<IeEmergencyPeriods> Emergency { get; set; } = [];

    /// <summary>How a yearly credit or cut-off becomes a week's or a month's figure.</summary>
    [JsonPropertyName("periodRounding")]
    public IePeriodRounding PeriodRounding { get; set; }

    [JsonPropertyName("sources")]
    public List<IeSource> Sources { get; set; } = [];

    /// <summary>The periods with a cut-off under emergency tax for the frequency; 0 means the higher rate on all pay from the first period.</summary>
    public int EmergencyPeriodsWithCutOff(IeRateFrequency frequency) =>
        Emergency.FirstOrDefault(e => e.Frequency == frequency)?.PeriodsWithCutOff ?? 0;
}

/// <summary>One frequency's emergency tax periods: these first periods get one period's share of the single person cut-off and no credits, and later ones the higher rate on all pay.</summary>
public sealed class IeEmergencyPeriods
{
    [JsonPropertyName("frequency")]
    public IeRateFrequency Frequency { get; set; }

    /// <summary>4 weeks, 2 fortnights, 1 four-week period or 1 month.</summary>
    [JsonPropertyName("periodsWithCutOff")]
    public int PeriodsWithCutOff { get; set; }
}

public enum IePeriodRounding
{
    /// <summary>Yearly ÷ 52 or ÷ 12 rounded up to the cent, as Revenue's Employers' Guide to PAYE does (4,250 ÷ 52 = 81.74).</summary>
    Up,

    /// <summary>Yearly ÷ 52 or ÷ 12 rounded to the nearest cent, as Revenue's web pages do (4,250 ÷ 52 = 81.73).</summary>
    Nearest,
}
