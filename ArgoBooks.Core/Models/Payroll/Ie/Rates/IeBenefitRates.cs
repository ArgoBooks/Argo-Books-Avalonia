namespace ArgoBooks.Core.Models.Payroll.Ie.Rates;

/// <summary>Benefit in kind: the company car table and reductions, when benefits are taxable, the small benefit exemption, loan rates and remote working.</summary>
public sealed class IeBenefitRates
{
    [JsonPropertyName("car")]
    public IeCarRates Car { get; set; } = new();

    /// <summary>Benefits are taxable when the employee's pay for the year, benefits included, is this or more; a director's always are.</summary>
    [JsonPropertyName("taxableFromPay")]
    public decimal TaxableFromPay { get; set; }

    /// <summary>The most small benefits a year that can be tax free.</summary>
    [JsonPropertyName("smallBenefitsMaxCount")]
    public int SmallBenefitsMaxCount { get; set; }

    /// <summary>The most the year's tax free small benefits can be worth together.</summary>
    [JsonPropertyName("smallBenefitsMaxTotal")]
    public decimal SmallBenefitsMaxTotal { get; set; }

    /// <summary>The specified interest rate on a preferential qualifying home loan, 4 meaning 4% a year.</summary>
    [JsonPropertyName("qualifyingHomeLoanPercent")]
    public decimal QualifyingHomeLoanPercent { get; set; }

    /// <summary>The specified interest rate on any other preferential loan.</summary>
    [JsonPropertyName("otherLoanPercent")]
    public decimal OtherLoanPercent { get; set; }

    /// <summary>The remote working daily allowance that is tax free; anything above it is pay.</summary>
    [JsonPropertyName("remoteWorkingDailyTaxFree")]
    public decimal RemoteWorkingDailyTaxFree { get; set; }

    [JsonPropertyName("sources")]
    public List<IeSource> Sources { get; set; } = [];
}

/// <summary>The company car's cash equivalent: the original market value less the reductions, times the percent for its CO2 category and business kilometres.</summary>
public sealed class IeCarRates
{
    /// <summary>Business kilometres a year in rising bands, the last one open.</summary>
    [JsonPropertyName("kmBands")]
    public List<IeKmBand> KmBands { get; set; } = [];

    /// <summary>Revenue's CO2 categories A1 to E in rising order of emissions.</summary>
    [JsonPropertyName("categories")]
    public List<IeCarCategory> Categories { get; set; } = [];

    /// <summary>The year's reduction in the original market value for the categories it applies to.</summary>
    [JsonPropertyName("categoryReduction")]
    public decimal CategoryReduction { get; set; }

    /// <summary>The further reduction for a battery electric car in the year; hybrids don't get it.</summary>
    [JsonPropertyName("electricReduction")]
    public decimal ElectricReduction { get; set; }

    [JsonPropertyName("lowKmRelief")]
    public IeLowKmRelief LowKmRelief { get; set; } = new();

    /// <summary>The category by Revenue's name, such as "A1", or null.</summary>
    public IeCarCategory? Category(string name) => Categories.FirstOrDefault(c => string.Equals(c.Category, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The category a car's CO2 emissions in grams a kilometre put it in.</summary>
    public IeCarCategory? CategoryForCo2(int gramsPerKm) =>
        Categories.FirstOrDefault(c => c.Co2UpTo == null || gramsPerKm <= c.Co2UpTo.Value);

    /// <summary>The index in KmBands, and in each category's Percents, of the band holding the business kilometres.</summary>
    public int KmBandIndexFor(int businessKm)
    {
        int index = KmBands.FindIndex(b => b.UpTo == null || businessKm <= b.UpTo.Value);
        return index < 0 ? KmBands.Count - 1 : index;
    }
}

/// <summary>A band of business kilometres a year in the car table.</summary>
public sealed class IeKmBand
{
    [JsonPropertyName("from")]
    public int From { get; set; }

    /// <summary>The highest kilometres in the band; null for the last band.</summary>
    [JsonPropertyName("upTo")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? UpTo { get; set; }
}

/// <summary>A CO2 emissions category and its percent of the reduced original market value in each business kilometre band.</summary>
public sealed class IeCarCategory
{
    /// <summary>Revenue's name: A1, A, B, C, D or E.</summary>
    [JsonPropertyName("category")]
    public string Category { get; set; } = string.Empty;

    /// <summary>The most CO2 in grams a kilometre the category covers; null for E, which covers everything above D.</summary>
    [JsonPropertyName("co2UpTo")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Co2UpTo { get; set; }

    /// <summary>Whether the year's category reduction applies; it doesn't for category E.</summary>
    [JsonPropertyName("reductionApplies")]
    public bool ReductionApplies { get; set; }

    /// <summary>One percent per business kilometre band, in the bands' order; 22.5 means 22.5%.</summary>
    [JsonPropertyName("percents")]
    public List<decimal> Percents { get; set; } = [];
}

/// <summary>The cut in a car's cash equivalent for an employee who drives few business kilometres but is mostly away from the workplace.</summary>
public sealed class IeLowKmRelief
{
    /// <summary>20 means the cash equivalent is cut by 20%.</summary>
    [JsonPropertyName("reductionPercent")]
    public decimal ReductionPercent { get; set; }

    /// <summary>The most business kilometres a year the relief allows.</summary>
    [JsonPropertyName("maxBusinessKm")]
    public int MaxBusinessKm { get; set; }

    /// <summary>The fewest business kilometres a year the relief needs.</summary>
    [JsonPropertyName("minBusinessKm")]
    public int MinBusinessKm { get; set; }

    /// <summary>The fewest hours a week on average the employee must work.</summary>
    [JsonPropertyName("minHoursPerWeek")]
    public int MinHoursPerWeek { get; set; }

    /// <summary>The least share of working time spent away from the employer's premises, 70 meaning 70%.</summary>
    [JsonPropertyName("minTimeAwayPercent")]
    public decimal MinTimeAwayPercent { get; set; }
}
