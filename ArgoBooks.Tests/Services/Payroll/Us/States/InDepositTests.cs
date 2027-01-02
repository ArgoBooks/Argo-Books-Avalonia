using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

/// <summary>Indiana's two monthly WH-1 schedules, by the 20th above $1,000 a month and by the 30th otherwise, as choices of their own.</summary>
public class InDepositTests
{
    private static UsStateRates Indiana(string fileId, DateTime date) => UsTestEditions.Load(fileId).StateFor("IN", date)!;

    private static DateTime Due(UsStateRates indiana, UsDepositFrequency frequency, DateTime payDate) =>
        UsDueDates.ByRule(Assert.Single(indiana.Deposits, d => d.Frequency == frequency).Due, payDate, [])!.Value;

    [Theory]
    [InlineData("2026-07", "2026-07-15")]
    [InlineData("2027-01", "2027-01-15")]
    public void EachDepositChoiceIsListedOnce(string fileId, string date)
    {
        UsStateRates indiana = Indiana(fileId, DateTime.Parse(date));

        Assert.Equal(indiana.Deposits.Count, indiana.Deposits.Select(d => d.Frequency).Distinct().Count());
    }

    [Theory]
    [InlineData("2026-07", "2026-08-14")]
    [InlineData("2027-01", "2027-03-12")]
    public void TheLargerMonthlyDepositorIsDueByThe20thAndTheSmallerByThe30th(string fileId, string payDate)
    {
        DateTime paid = DateTime.Parse(payDate);
        UsStateRates indiana = Indiana(fileId, paid);

        // DOR business FAQ: early filers by the 20th, others by the 30th; September 20, 2026 is a Sunday, so Monday the 21st.
        Assert.Equal(paid.Month == 8 ? new DateTime(2026, 9, 21) : new DateTime(2027, 4, 20), Due(indiana, UsDepositFrequency.MonthlyEarly, paid));
        Assert.Equal(paid.Month == 8 ? new DateTime(2026, 9, 30) : new DateTime(2027, 4, 30), Due(indiana, UsDepositFrequency.Monthly, paid));
    }

    [Fact]
    public void TheThirtiethIsTheLastDayOfFebruary()
    {
        // A January 2028 pay: February 29, 2028 is a Tuesday.
        Assert.Equal(new DateTime(2028, 2, 29), Due(Indiana("2027-01", new DateTime(2027, 1, 15)), UsDepositFrequency.Monthly, new DateTime(2028, 1, 14)));
    }

    [Fact]
    public void WithNoRuleTheEarlierMonthlyChoiceFallsBackToTheMonthlyDate() =>
        Assert.Equal(UsDueDates.ForFrequency(UsDepositFrequency.Monthly, new DateTime(2026, 8, 14), []),
            UsDueDates.ForFrequency(UsDepositFrequency.MonthlyEarly, new DateTime(2026, 8, 14), []));
}
