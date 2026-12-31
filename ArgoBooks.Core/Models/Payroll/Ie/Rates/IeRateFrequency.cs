namespace ArgoBooks.Core.Models.Payroll.Ie.Rates;

/// <summary>The pay frequencies Irish payroll runs, as the rate file names them.</summary>
public enum IeRateFrequency
{
    Weekly,
    Fortnightly,
    FourWeekly,
    Monthly,
}

public static class IeRateFrequencies
{
    /// <summary>The rate file's frequency for an app pay frequency, or null for one Irish payroll doesn't run, such as twice a month.</summary>
    public static IeRateFrequency? Of(PayFrequency frequency) => frequency.PeriodsPerYear() switch
    {
        52 => IeRateFrequency.Weekly,
        26 => IeRateFrequency.Fortnightly,
        13 => IeRateFrequency.FourWeekly,
        12 => IeRateFrequency.Monthly,
        _ => null,
    };
}
