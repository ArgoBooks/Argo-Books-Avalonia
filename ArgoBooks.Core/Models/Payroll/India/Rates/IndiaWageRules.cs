namespace ArgoBooks.Core.Models.Payroll.India.Rates;

/// <summary>The Labour Codes' wage rules: the half-of-pay limit on left-out items and the overtime rate.</summary>
public class IndiaWageRules
{
    /// <summary>Left-out items above this share of all pay are added back to wages, one half unless the government notifies another share.</summary>
    [JsonPropertyName("excludedShareLimit")]
    public decimal ExcludedShareLimit { get; set; }

    /// <summary>Overtime is paid at this many times the normal rate, at least twice.</summary>
    [JsonPropertyName("overtimeMultiplier")]
    public decimal OvertimeMultiplier { get; set; }

    /// <summary>The days a month's Code wages are divided by for the normal daily rate.</summary>
    [JsonPropertyName("overtimeDaysPerMonth")]
    public decimal OvertimeDaysPerMonth { get; set; }

    /// <summary>The hours a day's rate is divided by for the normal hourly rate.</summary>
    [JsonPropertyName("overtimeHoursPerDay")]
    public decimal OvertimeHoursPerDay { get; set; }

    [JsonPropertyName("sources")]
    public List<IndiaCentralSource> Sources { get; set; } = [];
}
