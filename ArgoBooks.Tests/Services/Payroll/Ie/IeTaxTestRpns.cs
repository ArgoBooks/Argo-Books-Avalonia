using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>RPNs and pay periods for the income tax and USC tests, at 2027's single person figures unless a test gives its own.</summary>
internal static class IeTaxTestRpns
{
    public static readonly IePayDays WeeklyFridays = new() { Frequency = PayFrequency.Weekly, On = true, Weekday = DayOfWeek.Friday };

    /// <summary>An employment that began before 2027, so every 2027 pay day counts.</summary>
    public static readonly DateTime LongServing = new(2024, 3, 4);

    public static IeRpn Rpn(IeTaxBasis basis = IeTaxBasis.Cumulative, decimal credits = 4_250m, decimal cutOff = 46_500m, int taxYear = 2027) => new()
    {
        RpnNumber = "1",
        TaxYear = taxYear,
        Ppsn = "0000003F",
        EffectiveDate = new DateTime(taxYear, 1, 1),
        IssueDate = new DateTime(taxYear - 1, 12, 15),
        Basis = basis,
        YearlyTaxCredits = credits,
        TaxRates = [new IeRateBand { Rate = 20m, YearlyCutOff = cutOff }, new IeRateBand { Rate = 40m }],
        UscStatus = IeUscStatus.Ordinary,
        UscRates =
        [
            new IeRateBand { Rate = 0.5m, YearlyCutOff = 12_012m },
            new IeRateBand { Rate = 2m, YearlyCutOff = 30_300m },
            new IeRateBand { Rate = 3m, YearlyCutOff = 70_044m },
            new IeRateBand { Rate = 8m },
        ],
    };

    /// <summary>The Friday of a 2027 tax week.</summary>
    public static DateTime Week(int week) => new DateTime(2027, 1, 1).AddDays(7 * (week - 1));

    public static IePayPeriod Weekly(int week, DateTime? start = null) =>
        IePeriods.For(PayFrequency.Weekly, Week(week), WeeklyFridays, start ?? LongServing);

    /// <summary>The last Friday of a 2027 month.</summary>
    public static IePayPeriod Monthly(int month, DateTime? start = null)
    {
        DateTime day = new DateTime(2027, month, 1).AddMonths(1).AddDays(-1);
        while (day.DayOfWeek != DayOfWeek.Friday)
        {
            day = day.AddDays(-1);
        }

        return IePeriods.For(PayFrequency.Monthly, day, null, start ?? LongServing);
    }
}
