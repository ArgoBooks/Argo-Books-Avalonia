namespace ArgoBooks.Core.Models.Payroll.Ie.Rates;

/// <summary>PRSI for Classes A, J, M and S: the dated rates, and for each frequency the subclass bands, the PRSI credit and the employer step.</summary>
public sealed class IePrsiRates
{
    /// <summary>The rates in force through the year, in date order, together covering it with no gap or overlap.</summary>
    [JsonPropertyName("ratePeriods")]
    public List<IePrsiRatePeriod> RatePeriods { get; set; } = [];

    /// <summary>One entry per frequency Irish payroll runs.</summary>
    [JsonPropertyName("frequencies")]
    public List<IePrsiFrequencyRates> Frequencies { get; set; } = [];

    /// <summary>The first day of the PRSI year's first week; each later week starts 7 days after the one before.</summary>
    [JsonPropertyName("yearStart")]
    public DateTime YearStart { get; set; }

    /// <summary>The PRSI credit falls by the pay above its taper start divided by this, the quotient rounded to the cent first.</summary>
    [JsonPropertyName("creditTaperDivisor")]
    public decimal CreditTaperDivisor { get; set; }

    /// <summary>An employee younger than this on the pay date is Class M by default.</summary>
    [JsonPropertyName("classMUnderAge")]
    public int ClassMUnderAge { get; set; }

    [JsonPropertyName("sources")]
    public List<IeSource> Sources { get; set; } = [];

    /// <summary>The rates in force on the pay date, which apply to the whole pay period; null outside the year.</summary>
    public IePrsiRatePeriod? RatePeriodOn(DateTime payDate) =>
        RatePeriods.FirstOrDefault(p => payDate.Date >= p.From.Date && payDate.Date <= p.To.Date);

    public IePrsiFrequencyRates? For(IeRateFrequency frequency) => Frequencies.FirstOrDefault(f => f.Frequency == frequency);

    public IePrsiFrequencyRates? For(PayFrequency frequency) => IeRateFrequencies.Of(frequency) is { } irish ? For(irish) : null;
}

/// <summary>The PRSI rates in force between two dates, as percents of all pay in the week or period (4.35 means 4.35%).</summary>
public sealed class IePrsiRatePeriod
{
    /// <summary>Such as "2027-10", stored on each pay line so a reader can tell which rates it was charged at.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("from")]
    public DateTime From { get; set; }

    [JsonPropertyName("to")]
    public DateTime To { get; set; }

    /// <summary>Charged in the subclasses whose band says the employee pays, less the PRSI credit where the band has it.</summary>
    [JsonPropertyName("classAEmployeePercent")]
    public decimal ClassAEmployeePercent { get; set; }

    /// <summary>On all pay when the pay is at or under the frequency's employer step.</summary>
    [JsonPropertyName("classAEmployerLowPercent")]
    public decimal ClassAEmployerLowPercent { get; set; }

    /// <summary>On all pay when the pay is over the frequency's employer step.</summary>
    [JsonPropertyName("classAEmployerHighPercent")]
    public decimal ClassAEmployerHighPercent { get; set; }

    /// <summary>A Class S director's own PRSI on all pay; the employer pays none.</summary>
    [JsonPropertyName("classSEmployeePercent")]
    public decimal ClassSEmployeePercent { get; set; }

    /// <summary>The employer's PRSI on all pay in Class J; the employee pays none.</summary>
    [JsonPropertyName("classJEmployerPercent")]
    public decimal ClassJEmployerPercent { get; set; }
}

/// <summary>One frequency's PRSI bands, credit and employer step, each worked on that period's pay.</summary>
public sealed class IePrsiFrequencyRates
{
    [JsonPropertyName("frequency")]
    public IeRateFrequency Frequency { get; set; }

    /// <summary>The insurable weeks a period counts: 1, 2 or 4; null for monthly, which counts the PRSI weeks that begin in the month.</summary>
    [JsonPropertyName("insurableWeeks")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? InsurableWeeks { get; set; }

    /// <summary>A0, AX, AL and A1 in rising order; pay below the first band's start is Class J.</summary>
    [JsonPropertyName("classA")]
    public List<IePrsiBand> ClassA { get; set; } = [];

    /// <summary>The PRSI credit that comes off the employee's Class A charge in the bands that have it.</summary>
    [JsonPropertyName("credit")]
    public IePrsiCredit Credit { get; set; } = new();

    /// <summary>Class A pay up to and including this is charged the employer's low rate on all of it, and pay above it the high rate on all of it.</summary>
    [JsonPropertyName("employerStep")]
    public decimal EmployerStep { get; set; }

    /// <summary>J0 and J1 in rising order.</summary>
    [JsonPropertyName("classJ")]
    public List<IePrsiBand> ClassJ { get; set; } = [];

    /// <summary>S0 and S1 in rising order.</summary>
    [JsonPropertyName("classS")]
    public List<IePrsiBand> ClassS { get; set; } = [];
}

/// <summary>A PRSI subclass and the period's pay it covers.</summary>
public sealed class IePrsiBand
{
    /// <summary>Revenue's subclass code, such as AX.</summary>
    [JsonPropertyName("subclass")]
    public string Subclass { get; set; } = string.Empty;

    [JsonPropertyName("from")]
    public decimal From { get; set; }

    /// <summary>The highest pay in the band; null for the last band.</summary>
    [JsonPropertyName("upTo")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? UpTo { get; set; }

    /// <summary>False where the employee's share is nil, as in A0, J0 and J1.</summary>
    [JsonPropertyName("employeePays")]
    public bool EmployeePays { get; set; }

    /// <summary>True where the PRSI credit comes off the employee's share, as in AX.</summary>
    [JsonPropertyName("creditApplies")]
    public bool CreditApplies { get; set; }
}

/// <summary>The PRSI credit: its full amount at the taper start, less the pay above that start divided by the taper divisor.</summary>
public sealed class IePrsiCredit
{
    [JsonPropertyName("maximum")]
    public decimal Maximum { get; set; }

    [JsonPropertyName("taperFrom")]
    public decimal TaperFrom { get; set; }
}
