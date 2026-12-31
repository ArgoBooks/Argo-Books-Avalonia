namespace ArgoBooks.Core.Models.Payroll.Ie.Rates;

/// <summary>MyFutureFund auto-enrolment: the year's contribution rates, the earnings cap, who NAERSA enrols, and the pay date deadline.</summary>
public sealed class IeMyFutureFundRates
{
    /// <summary>The year's employee rate on gross pay, 1.5 meaning 1.5%; the AEPN gives each employee's rate, which the pay run uses.</summary>
    [JsonPropertyName("employeePercent")]
    public decimal EmployeePercent { get; set; }

    /// <summary>The year's employer rate on gross pay; the AEPN gives each employee's rate, which the pay run uses.</summary>
    [JsonPropertyName("employerPercent")]
    public decimal EmployerPercent { get; set; }

    /// <summary>The State's top-up, which NAERSA pays and the payroll never handles; for help text only.</summary>
    [JsonPropertyName("statePercent")]
    public decimal StatePercent { get; set; }

    /// <summary>The gross pay a year per employment after which no more contributions are taken; the period that crosses it still counts in full.</summary>
    [JsonPropertyName("earningsCap")]
    public decimal EarningsCap { get; set; }

    /// <summary>The youngest age NAERSA enrols automatically.</summary>
    [JsonPropertyName("minimumAge")]
    public int MinimumAge { get; set; }

    /// <summary>The oldest age NAERSA enrols automatically.</summary>
    [JsonPropertyName("maximumAge")]
    public int MaximumAge { get; set; }

    /// <summary>The yearly earnings from all jobs at which NAERSA enrols someone automatically.</summary>
    [JsonPropertyName("eligibleEarnings")]
    public decimal EligibleEarnings { get; set; }

    /// <summary>The Irish time on the pay date by which contributions must be sent and paid.</summary>
    [JsonPropertyName("payDateDeadline")]
    public TimeSpan PayDateDeadline { get; set; }

    [JsonPropertyName("sources")]
    public List<IeSource> Sources { get; set; } = [];
}
