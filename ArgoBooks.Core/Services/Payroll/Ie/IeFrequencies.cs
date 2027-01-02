using ArgoBooks.Core.Models.Payroll;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>The four pay frequencies Irish payroll offers, with Revenue's names and the names the app shows.</summary>
public static class IeFrequencies
{
    public static IReadOnlyList<PayFrequency> All { get; } = [PayFrequency.Weekly, PayFrequency.Biweekly, PayFrequency.FourWeekly, PayFrequency.Monthly];

    public static bool IsIrish(PayFrequency frequency) => All.Contains(frequency);

    /// <summary>The name Revenue's payroll submission gives the frequency.</summary>
    public static string RevenueName(PayFrequency frequency) => frequency switch
    {
        PayFrequency.Weekly => "WEEKLY",
        PayFrequency.Biweekly => "FORTNIGHTLY",
        PayFrequency.FourWeekly => "FOUR_WEEKLY",
        PayFrequency.Monthly => "MONTHLY",
        _ => throw new NotSupportedException($"Irish payroll has no {frequency} pay."),
    };

    /// <summary>The name the app shows, which calls every two weeks fortnightly as Ireland does.</summary>
    public static string DisplayName(PayFrequency frequency) => frequency switch
    {
        PayFrequency.Weekly => "Weekly",
        PayFrequency.Biweekly => "Fortnightly",
        PayFrequency.FourWeekly => "Four-weekly",
        PayFrequency.Monthly => "Monthly",
        _ => throw new NotSupportedException($"Irish payroll has no {frequency} pay."),
    };
}
