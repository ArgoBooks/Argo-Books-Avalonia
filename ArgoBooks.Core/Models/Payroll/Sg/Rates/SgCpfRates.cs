namespace ArgoBooks.Core.Models.Payroll.Sg.Rates;

/// <summary>CPF's ceilings, wage bands, rate tables and late payment interest.</summary>
public sealed class SgCpfRates
{
    /// <summary>The most ordinary wages a month that CPF is paid on.</summary>
    [JsonPropertyName("owCeiling")]
    public decimal OwCeiling { get; set; }

    /// <summary>The year's limit on ordinary and additional wages together, which sets the AW ceiling.</summary>
    [JsonPropertyName("annualCeiling")]
    public decimal AnnualCeiling { get; set; }

    /// <summary>Total wages a month up to this get no CPF.</summary>
    [JsonPropertyName("noCpfUpTo")]
    public decimal NoCpfUpTo { get; set; }

    /// <summary>Total wages above this have an employee share, phased in until the full rate.</summary>
    [JsonPropertyName("employeeShareFrom")]
    public decimal EmployeeShareFrom { get; set; }

    /// <summary>Total wages above this pay the full rates.</summary>
    [JsonPropertyName("fullRateFrom")]
    public decimal FullRateFrom { get; set; }

    /// <summary>Tables 1 to 5, by citizenship, PR year and PR rate choice.</summary>
    [JsonPropertyName("tables")]
    public List<SgCpfTable> Tables { get; set; } = [];

    [JsonPropertyName("lateInterestMonthlyPercent")]
    public decimal LateInterestMonthlyPercent { get; set; }

    [JsonPropertyName("lateInterestMinimum")]
    public decimal LateInterestMinimum { get; set; }

    /// <summary>The day of the month after the wage month that CPF is due by.</summary>
    [JsonPropertyName("dueDayOfNextMonth")]
    public int DueDayOfNextMonth { get; set; }
}

/// <summary>One of CPF's rate tables, with a band per age group.</summary>
public sealed class SgCpfTable
{
    /// <summary>"1" to "5".</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("bands")]
    public List<SgCpfBand> Bands { get; set; } = [];
}

/// <summary>The CPF rates for one age group, as percents of wages.</summary>
public sealed class SgCpfBand
{
    /// <summary>Such as "Above 60 to 65".</summary>
    [JsonPropertyName("label")]
    public string Label { get; set; } = string.Empty;

    /// <summary>The age the band starts above: 0, 55, 60, 65 or 70.</summary>
    [JsonPropertyName("ageAbove")]
    public int AgeAbove { get; set; }

    [JsonPropertyName("employer")]
    public decimal Employer { get; set; }

    [JsonPropertyName("employee")]
    public decimal Employee { get; set; }

    /// <summary>The share of wages above the employee-share threshold that the employee pays while the rate phases in.</summary>
    [JsonPropertyName("phaseIn")]
    public decimal PhaseIn { get; set; }
}
