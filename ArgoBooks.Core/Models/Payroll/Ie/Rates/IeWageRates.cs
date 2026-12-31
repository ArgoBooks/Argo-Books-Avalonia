namespace ArgoBooks.Core.Models.Payroll.Ie.Rates;

/// <summary>The minimum wage by age with the board and lodging allowances, statutory sick pay and the annual leave entitlement.</summary>
public sealed class IeWageRates
{
    /// <summary>The minimum hourly rate by age in falling order of age, the adult rate first.</summary>
    [JsonPropertyName("minimumWage")]
    public List<IeMinimumWageBand> MinimumWage { get; set; } = [];

    /// <summary>What board counts for towards the minimum wage, per hour worked.</summary>
    [JsonPropertyName("boardPerHour")]
    public decimal BoardPerHour { get; set; }

    /// <summary>What lodging counts for towards the minimum wage, per week.</summary>
    [JsonPropertyName("lodgingPerWeek")]
    public decimal LodgingPerWeek { get; set; }

    /// <summary>What lodging counts for towards the minimum wage, per day.</summary>
    [JsonPropertyName("lodgingPerDay")]
    public decimal LodgingPerDay { get; set; }

    [JsonPropertyName("sickPay")]
    public IeSickPayRates SickPay { get; set; } = new();

    /// <summary>The statutory annual leave a leave year, in working weeks.</summary>
    [JsonPropertyName("annualLeaveWeeks")]
    public int AnnualLeaveWeeks { get; set; }

    [JsonPropertyName("sources")]
    public List<IeSource> Sources { get; set; } = [];

    /// <summary>The minimum wage band for someone of the age, or null when no band starts at or below it.</summary>
    public IeMinimumWageBand? MinimumFor(int age) =>
        MinimumWage.Where(b => b.FromAge <= age).OrderByDescending(b => b.FromAge).FirstOrDefault();
}

/// <summary>The minimum hourly rate from an age until the next band's age.</summary>
public sealed class IeMinimumWageBand
{
    /// <summary>The age the band starts at; 0 for the youngest band.</summary>
    [JsonPropertyName("fromAge")]
    public int FromAge { get; set; }

    /// <summary>The band's share of the adult rate, 90 meaning 90%.</summary>
    [JsonPropertyName("percent")]
    public decimal Percent { get; set; }

    /// <summary>The hourly rate, the share of the adult rate rounded to the cent.</summary>
    [JsonPropertyName("hourly")]
    public decimal Hourly { get; set; }
}

/// <summary>Statutory sick pay, which the employer pays as ordinary pay.</summary>
public sealed class IeSickPayRates
{
    /// <summary>The most statutory sick days a calendar year.</summary>
    [JsonPropertyName("daysPerYear")]
    public int DaysPerYear { get; set; }

    /// <summary>The share of normal daily pay paid, 70 meaning 70%.</summary>
    [JsonPropertyName("percent")]
    public decimal Percent { get; set; }

    /// <summary>The most statutory sick pay for a day.</summary>
    [JsonPropertyName("dailyCap")]
    public decimal DailyCap { get; set; }

    /// <summary>The continuous service in weeks an employee needs before statutory sick pay is due.</summary>
    [JsonPropertyName("serviceWeeks")]
    public int ServiceWeeks { get; set; }

    /// <summary>The weeks before the first sick day whose pay is averaged when pay varies.</summary>
    [JsonPropertyName("averagingWeeks")]
    public int AveragingWeeks { get; set; }
}
