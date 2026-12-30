using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>Pay days moved off weekends and public holidays, and the weekly and fortnightly periods they close.</summary>
public class ZaPayDaysTests
{
    private static readonly DateTime[] Holidays2027 =
    [
        new(2026, 3, 21), new(2026, 4, 3), new(2026, 4, 6), new(2026, 4, 27), new(2026, 5, 1),
        new(2026, 6, 16), new(2026, 8, 9), new(2026, 8, 10), new(2026, 9, 24), new(2026, 12, 16),
        new(2026, 12, 25), new(2026, 12, 26), new(2027, 1, 1),
    ];

    [Fact]
    public void WeekendsAndPublicHolidaysAreNotWorkingDays()
    {
        Assert.True(ZaPayDays.IsWorkingDay(new DateTime(2026, 12, 24), Holidays2027));
        Assert.False(ZaPayDays.IsWorkingDay(new DateTime(2026, 12, 25), Holidays2027));
        Assert.False(ZaPayDays.IsWorkingDay(new DateTime(2026, 12, 19), Holidays2027));
        Assert.False(ZaPayDays.IsWorkingDay(new DateTime(2026, 12, 20), Holidays2027));
    }

    [Fact]
    public void TheTwentyFifthMovesToTheWorkingDayBefore()
    {
        DateTime[] expected =
        [
            new(2026, 3, 25), new(2026, 4, 24), new(2026, 5, 25), new(2026, 6, 25), new(2026, 7, 24),
            new(2026, 8, 25), new(2026, 9, 25), new(2026, 10, 23), new(2026, 11, 25), new(2026, 12, 24),
        ];

        DateTime[] actual = Enumerable.Range(3, 10)
            .Select(month => ZaPayDays.MonthlyPayDate(2026, month, 25, Holidays2027, toDayAfter: false))
            .ToArray();

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void NewYearsDayMovesBackToTheLastDayOfDecember()
    {
        Assert.Equal(new DateTime(2026, 12, 31), ZaPayDays.Move(new DateTime(2027, 1, 1), Holidays2027, toDayAfter: false));
    }

    [Fact]
    public void AClosedDayCanMoveToTheWorkingDayAfter()
    {
        Assert.Equal(new DateTime(2026, 12, 28), ZaPayDays.Move(new DateTime(2026, 12, 25), Holidays2027, toDayAfter: true));
        Assert.Equal(new DateTime(2026, 4, 28), ZaPayDays.MonthlyPayDate(2026, 4, 25, Holidays2027, toDayAfter: true));
    }

    [Fact]
    public void AMonthlyPayDayMovedForwardNeverLeavesItsMonth()
    {
        Assert.Equal(new DateTime(2027, 2, 26), ZaPayDays.MonthlyPayDate(2027, 2, 28, Holidays2027, toDayAfter: true));
    }

    [Fact]
    public void AWorkingDayStaysPut()
    {
        Assert.Equal(new DateTime(2026, 12, 24), ZaPayDays.Move(new DateTime(2026, 12, 24), Holidays2027, toDayAfter: true));
    }

    [Fact]
    public void PayDayZeroIsTheLastWorkingDayOfTheMonth()
    {
        Assert.Equal(new DateTime(2026, 4, 30), ZaPayDays.MonthlyPayDate(2026, 4, 0, Holidays2027, toDayAfter: false));
        Assert.Equal(new DateTime(2026, 10, 30), ZaPayDays.MonthlyPayDate(2026, 10, 0, Holidays2027, toDayAfter: true));
    }

    [Fact]
    public void ADayPastTheMonthsEndIsItsLastDay()
    {
        Assert.Equal(new DateTime(2026, 2, 27), ZaPayDays.MonthlyPayDate(2026, 2, 31, Holidays2027, toDayAfter: false));
        Assert.Equal(new DateTime(2026, 6, 30), ZaPayDays.MonthlyPayDate(2026, 6, 31, Holidays2027, toDayAfter: false));
    }

    [Fact]
    public void AWeekIsTheSevenDaysEndingOnTheSetPayDay()
    {
        Assert.Equal((new DateTime(2026, 12, 12), new DateTime(2026, 12, 18)), ZaPayDays.WeekEnding(new DateTime(2026, 12, 18)));
        Assert.Equal((new DateTime(2026, 12, 19), new DateTime(2026, 12, 25)), ZaPayDays.WeekEnding(new DateTime(2026, 12, 25)));
    }

    [Fact]
    public void AFortnightIsTheFourteenDaysEndingOnTheSetPayDay()
    {
        Assert.Equal((new DateTime(2026, 12, 12), new DateTime(2026, 12, 25)), ZaPayDays.FortnightEnding(new DateTime(2026, 12, 25)));
    }

    [Fact]
    public void TheNextWeeklyPayDayIsTheNextSetWeekday()
    {
        Assert.Equal(new DateTime(2027, 1, 1), NextNominal(new DateTime(2026, 12, 25), PayFrequency.Weekly));
        Assert.Equal(new DateTime(2026, 12, 25), NextNominal(new DateTime(2026, 12, 24), PayFrequency.Weekly));
    }

    [Fact]
    public void FortnightsCountInFourteensFromTheFirstPayDay()
    {
        var first = new DateTime(2026, 7, 3);
        Assert.Equal(new DateTime(2026, 7, 17), NextNominal(first, PayFrequency.Biweekly, first));
        Assert.Equal(new DateTime(2026, 7, 17), NextNominal(new DateTime(2026, 7, 16), PayFrequency.Biweekly, first));
        Assert.Equal(new DateTime(2026, 7, 31), NextNominal(new DateTime(2026, 7, 17), PayFrequency.Biweekly, first));
        Assert.Equal(new DateTime(2026, 7, 3), NextNominal(new DateTime(2026, 6, 25), PayFrequency.Biweekly, first));
        Assert.Equal(new DateTime(2026, 6, 19), NextNominal(new DateTime(2026, 6, 18), PayFrequency.Biweekly, first));
    }

    [Fact]
    public void FortnightlyPayNeedsTheFirstPayDay()
    {
        Assert.Throws<ZaPayrollNotSupportedException>(() => NextNominal(new DateTime(2026, 7, 3), PayFrequency.Biweekly));
    }

    [Fact]
    public void TheNextMonthlyPayDayIsTheSetDayOfTheFollowingMonth()
    {
        Assert.Equal(new DateTime(2027, 1, 25), NextNominal(new DateTime(2026, 12, 31), PayFrequency.Monthly));
        Assert.Equal(new DateTime(2026, 12, 25), NextNominal(new DateTime(2026, 11, 30), PayFrequency.Monthly));
        Assert.Equal(new DateTime(2026, 12, 25), NextNominal(new DateTime(2026, 12, 24), PayFrequency.Monthly));
    }

    [Fact]
    public void TheNextLastDayPayDayIsTheFollowingMonthsEnd()
    {
        Assert.Equal(new DateTime(2027, 1, 31), NextNominal(new DateTime(2026, 12, 31), PayFrequency.Monthly, monthlyPayDay: 0));
        Assert.Equal(new DateTime(2027, 2, 28), NextNominal(new DateTime(2027, 1, 31), PayFrequency.Monthly, monthlyPayDay: 31));
    }

    [Fact]
    public void TwiceMonthlyPayHasNoNextPayDay()
    {
        Assert.Throws<ZaPayrollNotSupportedException>(() => NextNominal(new DateTime(2026, 12, 31), PayFrequency.SemiMonthly));
    }

    [Fact]
    public void TheSetupsMoveRuleAndPayDaysAreUsed()
    {
        Assert.Equal(new DateTime(2026, 12, 31), ZaPayDays.Move(new DateTime(2027, 1, 1), Holidays2027, ZaPayDayMove.WorkingDayBefore));
        Assert.Equal(new DateTime(2026, 12, 28), ZaPayDays.Move(new DateTime(2026, 12, 25), Holidays2027, ZaPayDayMove.WorkingDayAfter));
        Assert.Equal(new DateTime(2026, 12, 24), ZaPayDays.MonthlyPayDate(2026, 12, 25, Holidays2027, ZaPayDayMove.WorkingDayBefore));

        var setup = new ZaPayrollSetup { MonthlyPayDay = 25, WeeklyPayDay = DayOfWeek.Friday, FortnightFirstPayDay = new DateTime(2026, 7, 3) };
        Assert.Equal(new DateTime(2027, 1, 25), ZaPayDays.NextNominalPayDay(new DateTime(2026, 12, 31), PayFrequency.Monthly, setup));
        Assert.Equal(new DateTime(2027, 1, 1), ZaPayDays.NextNominalPayDay(new DateTime(2026, 12, 25), PayFrequency.Weekly, setup));
        Assert.Equal(new DateTime(2026, 7, 17), ZaPayDays.NextNominalPayDay(new DateTime(2026, 7, 3), PayFrequency.Biweekly, setup));
    }

    private static DateTime NextNominal(DateTime after, PayFrequency frequency, DateTime? fortnightFirstPayDay = null, int monthlyPayDay = 25) =>
        ZaPayDays.NextNominalPayDay(after, frequency, monthlyPayDay, DayOfWeek.Friday, fortnightFirstPayDay);
}
