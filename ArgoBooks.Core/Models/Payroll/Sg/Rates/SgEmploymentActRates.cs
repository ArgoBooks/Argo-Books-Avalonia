namespace ArgoBooks.Core.Models.Payroll.Sg.Rates;

/// <summary>The Employment Act's salary limits, overtime rules, payment deadlines, deduction limits and annual leave.</summary>
public sealed class SgEmploymentActRates
{
    /// <summary>Part 4 covers a workman earning up to this basic a month.</summary>
    [JsonPropertyName("workmanBasicLimit")]
    public decimal WorkmanBasicLimit { get; set; }

    /// <summary>Part 4 covers anyone else who isn't a manager or executive earning up to this basic a month.</summary>
    [JsonPropertyName("nonWorkmanBasicLimit")]
    public decimal NonWorkmanBasicLimit { get; set; }

    /// <summary>The highest hourly basic a non-workman's overtime is worked out on.</summary>
    [JsonPropertyName("nonWorkmanHourlyCap")]
    public decimal NonWorkmanHourlyCap { get; set; }

    [JsonPropertyName("overtimeMultiplier")]
    public decimal OvertimeMultiplier { get; set; }

    /// <summary>The normal hours of work a week, which the hourly basic is worked out from.</summary>
    [JsonPropertyName("hoursPerWeek")]
    public decimal HoursPerWeek { get; set; }

    /// <summary>The most overtime hours allowed in a month.</summary>
    [JsonPropertyName("monthlyOvertimeLimit")]
    public decimal MonthlyOvertimeLimit { get; set; }

    /// <summary>Days after the end of the month that salary must be paid within.</summary>
    [JsonPropertyName("payWithinDays")]
    public int PayWithinDays { get; set; }

    /// <summary>Days after the end of the month that overtime pay must be paid within.</summary>
    [JsonPropertyName("overtimePayWithinDays")]
    public int OvertimePayWithinDays { get; set; }

    [JsonPropertyName("damageLimitPercent")]
    public decimal DamageLimitPercent { get; set; }

    [JsonPropertyName("accommodationLimitPercent")]
    public decimal AccommodationLimitPercent { get; set; }

    [JsonPropertyName("advanceLimitPercent")]
    public decimal AdvanceLimitPercent { get; set; }

    /// <summary>The most of a month's pay that all deductions together may take, except on a final pay.</summary>
    [JsonPropertyName("totalDeductionLimitPercent")]
    public decimal TotalDeductionLimitPercent { get; set; }

    /// <summary>Annual leave days by year of service, the first entry for the 1st year and the last for every year after.</summary>
    [JsonPropertyName("annualLeaveDays")]
    public List<int> AnnualLeaveDays { get; set; } = [];
}
