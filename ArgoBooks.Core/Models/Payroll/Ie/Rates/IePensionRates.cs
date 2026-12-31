namespace ArgoBooks.Core.Models.Payroll.Ie.Rates;

/// <summary>The limits on employee pension contributions that come off pay for income tax, and on employer PRSA contributions that aren't pay.</summary>
public sealed class IePensionRates
{
    /// <summary>The age-related limits in rising order of age, each a percent of the year's pay capped at the earnings cap.</summary>
    [JsonPropertyName("ageLimits")]
    public List<IePensionAgeLimit> AgeLimits { get; set; } = [];

    /// <summary>The most pay a year the age-related limits are worked out on.</summary>
    [JsonPropertyName("earningsCap")]
    public decimal EarningsCap { get; set; }

    /// <summary>The limit on income continuance contributions, 10 meaning 10% of the year's total income.</summary>
    [JsonPropertyName("incomeContinuancePercent")]
    public decimal IncomeContinuancePercent { get; set; }

    /// <summary>Employer PRSA contributions above this percent of the employee's pay for the year are a benefit.</summary>
    [JsonPropertyName("employerPrsaLimitPercent")]
    public decimal EmployerPrsaLimitPercent { get; set; }

    [JsonPropertyName("sources")]
    public List<IeSource> Sources { get; set; } = [];

    /// <summary>The age-related limit in percent for someone of the age, or 0 when no limit starts at or below it.</summary>
    public decimal LimitPercentFor(int age) =>
        AgeLimits.Where(l => l.FromAge <= age).OrderByDescending(l => l.FromAge).FirstOrDefault()?.Percent ?? 0m;
}

/// <summary>The age-related limit that applies from an age until the next limit's age.</summary>
public sealed class IePensionAgeLimit
{
    [JsonPropertyName("fromAge")]
    public int FromAge { get; set; }

    [JsonPropertyName("percent")]
    public decimal Percent { get; set; }
}
