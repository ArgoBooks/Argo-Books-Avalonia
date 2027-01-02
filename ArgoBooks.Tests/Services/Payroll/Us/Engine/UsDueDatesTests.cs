using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.Engine;

/// <summary>
/// Deposit due dates on the real 2026 calendar, with the 2026 and 2027 legal holidays from the repo's 2026-07 federal file
/// (Publication 15 (2026) page 34 and Publication 15 (2027) page 34), with DC Emancipation Day only in the IRS list.
/// </summary>
public class UsDueDatesTests
{
    private static readonly UsFederalRates Federal = UsTestEditions.Load("2026-07").Federal;

    private static readonly IReadOnlyCollection<DateTime> Holidays = Federal.Holidays;

    private static DateTime D(int year, int month, int day) => new(year, month, day);

    private static IReadOnlyDictionary<DateTime, UsIrsDue> Irs(UsIrsDepositSchedule schedule, DateTime asOf, bool form944 = false,
        params (DateTime Day, decimal Amount)[] liabilities) =>
        UsDueDates.Irs(liabilities.Select(l => new UsIrsLiability(l.Day, l.Amount)), schedule, form944, _ => Federal.Deposits, Holidays, asOf);

    #region Business days

    [Fact]
    public void TheEditionsHolidaysAreTheIrsLegalHolidaysWithoutEmancipationDay()
    {
        Assert.Contains(D(2026, 12, 25), Holidays);
        Assert.Contains(D(2027, 1, 1), Holidays);
        Assert.DoesNotContain(D(2026, 4, 16), Holidays);
        Assert.Equal(new[] { D(2026, 4, 16), D(2027, 4, 16) }, Federal.IrsHolidays);
        Assert.Equal(Federal.IrsHolidays, UsTestEditions.Load("2027-01").Federal.IrsHolidays);
    }

    [Fact(DisplayName = "Semiweekly: Emancipation Day Friday April 16, 2027 adds a day for IRS deposits (Pub 15 2027 p.34)")]
    public void SemiweeklyEmancipationDay()
    {
        var irs = Holidays.Concat(Federal.IrsHolidays).ToHashSet();

        // Saturday April 10 ends its period Tuesday April 13: Wednesday, Thursday, then the holiday, so Monday April 19.
        Assert.Equal(D(2027, 4, 19), UsDueDates.Semiweekly(D(2027, 4, 10), irs));
        Assert.Equal(D(2027, 4, 16), UsDueDates.Semiweekly(D(2027, 4, 10), Holidays));
    }

    [Theory(DisplayName = "A date on a weekend or holiday rolls to the next business day")]
    [InlineData("2026-09-15", "2026-09-15")] // Tuesday
    [InlineData("2026-03-15", "2026-03-16")] // Sunday to Monday
    [InlineData("2026-02-15", "2026-02-17")] // Sunday, then Washington's Birthday Monday February 16
    [InlineData("2026-12-25", "2026-12-28")] // Christmas Friday, then the weekend
    [InlineData("2027-01-01", "2027-01-04")] // New Year's Day Friday, then the weekend
    public void OnOrAfter(string date, string expected) =>
        Assert.Equal(DateTime.Parse(expected), UsDueDates.OnOrAfter(DateTime.Parse(date), Holidays));

    #endregion

    #region IRS monthly and semiweekly

    [Theory(DisplayName = "Monthly: the 15th of the next month (Pub 15 2026 p.33), rolled")]
    [InlineData("2026-08-14", "2026-09-15")] // Tuesday September 15
    [InlineData("2026-03-27", "2026-04-15")] // Spruce Co.: March paydays are due April 15 (p.34)
    [InlineData("2026-01-30", "2026-02-17")] // February 15 is a Sunday and February 16 Washington's Birthday
    [InlineData("2026-10-23", "2026-11-16")] // November 15 is a Sunday
    public void Monthly(string payDate, string expected) =>
        Assert.Equal(DateTime.Parse(expected), UsDueDates.Monthly(DateTime.Parse(payDate), Holidays));

    [Theory(DisplayName = "Semiweekly: three business days after the Wednesday-Friday or Saturday-Tuesday period (Pub 15 2026 p.33-34)")]
    [InlineData("2026-05-29", "2026-06-03")] // Green, Inc.: Friday May 29 payday deposited by Wednesday June 3 (p.34)
    [InlineData("2026-09-30", "2026-10-07")] // Wednesday September 30 and Friday October 2 are both due Wednesday October 7 (p.33)
    [InlineData("2026-10-02", "2026-10-07")]
    [InlineData("2026-06-26", "2026-07-01")] // the shortfall example's Friday June 26 pay date and its Wednesday July 1 deposit (p.35)
    [InlineData("2026-03-07", "2026-03-13")] // Saturday: the period ends Tuesday March 10, so Friday March 13
    [InlineData("2026-03-10", "2026-03-13")] // Tuesday to Friday
    [InlineData("2027-03-04", "2027-03-10")] // Thursday to the next Wednesday
    [InlineData("2027-03-09", "2027-03-12")] // Tuesday to Friday
    public void Semiweekly(string payDate, string expected) =>
        Assert.Equal(DateTime.Parse(expected), UsDueDates.Semiweekly(DateTime.Parse(payDate), Holidays));

    [Theory(DisplayName = "Semiweekly: a holiday in the three weekdays after the period adds a day (Pub 15 2026 p.34)")]
    [InlineData("2026-01-16", "2026-01-22")] // Friday, then Martin Luther King Jr. Day Monday: Thursday, as in the publication's example
    [InlineData("2026-09-04", "2026-09-10")] // Friday, then Labor Day Monday
    [InlineData("2026-11-24", "2026-11-30")] // Tuesday: Wednesday, Thanksgiving Thursday, Friday, so Monday
    [InlineData("2026-12-25", "2026-12-30")] // Friday December 25 itself is Christmas; the three weekdays after it, December 28 to 30, are business days
    [InlineData("2026-12-22", "2026-12-28")] // Tuesday: Wednesday, Thursday, Christmas Friday, so Monday
    [InlineData("2026-12-29", "2027-01-04")] // Tuesday: Wednesday, Thursday, New Year's Day Friday, so Monday
    public void SemiweeklyHoliday(string payDate, string expected) =>
        Assert.Equal(DateTime.Parse(expected), UsDueDates.Semiweekly(DateTime.Parse(payDate), Holidays));

    #endregion

    #region $100,000 next-day rule

    [Fact(DisplayName = "Next day: Elm, Inc.'s $40,000 on May 6 and $60,000 on May 8 are both due Monday May 11 (Pub 15 2026 p.35)")]
    public void ElmIncNextDay()
    {
        var due = Irs(UsIrsDepositSchedule.Monthly, D(2026, 5, 31), false, (D(2026, 5, 6), 40_000m), (D(2026, 5, 8), 60_000m));

        Assert.Equal(new UsIrsDue(D(2026, 5, 11), true), due[D(2026, 5, 6)]);
        Assert.Equal(new UsIrsDue(D(2026, 5, 11), true), due[D(2026, 5, 8)]);
    }

    [Fact(DisplayName = "Next day: Elm, Inc. is a semiweekly depositor from May 9 for the rest of 2026 and 2027 (Pub 15 2026 p.35)")]
    public void ElmIncBecomesSemiweekly()
    {
        var due = Irs(UsIrsDepositSchedule.Monthly, D(2027, 1, 31), false,
            (D(2026, 5, 6), 40_000m), (D(2026, 5, 8), 60_000m), (D(2026, 5, 15), 10_000m), (D(2027, 1, 8), 5_000m));

        // Friday May 15: Monday 18, Tuesday 19, Wednesday 20, rather than the monthly June 15.
        Assert.Equal(new UsIrsDue(D(2026, 5, 20), false), due[D(2026, 5, 15)]);

        // Friday January 8, 2027: Monday 11, Tuesday 12, Wednesday 13, rather than the monthly February 16.
        Assert.Equal(new UsIrsDue(D(2027, 1, 13), false), due[D(2027, 1, 8)]);
    }

    [Fact(DisplayName = "Next day: Fir Co.'s $110,000 Monday is due Tuesday and the $30,000 Tuesday starts anew, due Friday (Pub 15 2026 p.35)")]
    public void FirCoStartsAnew()
    {
        var due = Irs(UsIrsDepositSchedule.Semiweekly, D(2026, 6, 30), false, (D(2026, 6, 8), 110_000m), (D(2026, 6, 9), 30_000m));

        Assert.Equal(new UsIrsDue(D(2026, 6, 9), true), due[D(2026, 6, 8)]);
        Assert.Equal(new UsIrsDue(D(2026, 6, 12), false), due[D(2026, 6, 9)]);
    }

    [Fact(DisplayName = "Next day: $95,000 Tuesday and $10,000 Wednesday are in different periods, so neither is next day (Pub 15 2026 p.34-35)")]
    public void AccumulationStopsAtThePeriodEnd()
    {
        var due = Irs(UsIrsDepositSchedule.Semiweekly, D(2026, 8, 31), false, (D(2026, 8, 11), 95_000m), (D(2026, 8, 12), 10_000m));

        // Tuesday August 11 is due Friday August 14; Wednesday August 12 the next Wednesday, August 19.
        Assert.Equal(new UsIrsDue(D(2026, 8, 14), false), due[D(2026, 8, 11)]);
        Assert.Equal(new UsIrsDue(D(2026, 8, 19), false), due[D(2026, 8, 12)]);
    }

    [Theory(DisplayName = "Next day: a run's $100,000 is due the next business day; a cent less follows the monthly schedule")]
    [InlineData("100000.00", "2026-12-28", true)] // Thursday December 24: Christmas Friday, then the weekend
    [InlineData("99999.99", "2027-01-15", false)] // the 15th of January, a Friday
    public void TheHundredThousandDollarRule(string amount, string expected, bool nextDay)
    {
        var due = Irs(UsIrsDepositSchedule.Monthly, D(2026, 12, 31), false, (D(2026, 12, 24), decimal.Parse(amount)));

        Assert.Equal(new UsIrsDue(DateTime.Parse(expected), nextDay), due[D(2026, 12, 24)]);
    }

    #endregion

    #region Paying with the return

    [Fact(DisplayName = "941: a finished quarter under $2,500 is paid with the return by April 30 (Pub 15 2026 p.31)")]
    public void QuarterUnderTheDeMinimisIsPaidWithTheReturn()
    {
        (DateTime, decimal)[] q1 = [(D(2026, 1, 30), 800m), (D(2026, 2, 27), 800m), (D(2026, 3, 27), 800m)];

        // $2,400 for the quarter, under $2,500, once the quarter is over: the Form 941 due date, Thursday April 30.
        var after = Irs(UsIrsDepositSchedule.Monthly, D(2026, 4, 1), false, q1);
        Assert.All(q1, l => Assert.Equal(new UsIrsDue(D(2026, 4, 30), false), after[l.Item1]));

        // Before the quarter is over its total isn't known, so the monthly dates stand: February 17, March 16 and April 15.
        var during = Irs(UsIrsDepositSchedule.Monthly, D(2026, 3, 31), false, q1);
        Assert.Equal(D(2026, 2, 17), during[D(2026, 1, 30)].DueDate);
        Assert.Equal(D(2026, 3, 16), during[D(2026, 2, 27)].DueDate);
        Assert.Equal(D(2026, 4, 15), during[D(2026, 3, 27)].DueDate);
    }

    [Fact(DisplayName = "941: a quarter of exactly $2,500 isn't under the de minimis, so it keeps the deposit schedule")]
    public void QuarterAtTheDeMinimisKeepsTheSchedule()
    {
        var due = Irs(UsIrsDepositSchedule.Monthly, D(2026, 10, 1), false, (D(2026, 8, 14), 1_250m), (D(2026, 9, 11), 1_250m));

        Assert.Equal(D(2026, 9, 15), due[D(2026, 8, 14)].DueDate);
        Assert.Equal(D(2026, 10, 15), due[D(2026, 9, 11)].DueDate);
    }

    [Fact(DisplayName = "944: a year under $2,500 is paid with Form 944, due February 1, 2027 for 2026 (Form 944 instructions 2026 p.5)")]
    public void Form944YearUnderTheDeMinimis()
    {
        var due = Irs(UsIrsDepositSchedule.Monthly, D(2027, 1, 4), true, (D(2026, 8, 14), 600m), (D(2026, 11, 13), 600m));

        // January 31, 2027 is a Sunday.
        Assert.Equal(new UsIrsDue(D(2027, 2, 1), false), due[D(2026, 8, 14)]);
        Assert.Equal(new UsIrsDue(D(2027, 2, 1), false), due[D(2026, 11, 13)]);
    }

    [Fact(DisplayName = "944: a year of $2,500 or more with quarters under $2,500 is deposited after each quarter (Form 944 instructions 2026)")]
    public void Form944QuarterUnderTheDeMinimis()
    {
        var due = Irs(UsIrsDepositSchedule.Monthly, D(2027, 1, 4), true, (D(2026, 8, 14), 2_000m), (D(2026, 11, 13), 2_000m));

        // $4,000 for the year. The third quarter's $2,000 by October 31, a Saturday, so November 2; the fourth's by January 31, a Sunday.
        Assert.Equal(D(2026, 11, 2), due[D(2026, 8, 14)].DueDate);
        Assert.Equal(D(2027, 2, 1), due[D(2026, 11, 13)].DueDate);
    }

    [Fact(DisplayName = "944: a quarter of $2,500 or more follows the deposit schedule")]
    public void Form944QuarterOverTheDeMinimis()
    {
        var due = Irs(UsIrsDepositSchedule.Monthly, D(2026, 11, 30), true, (D(2026, 8, 14), 3_000m));

        Assert.Equal(D(2026, 9, 15), due[D(2026, 8, 14)].DueDate);
    }

    [Fact(DisplayName = "944: a year still running keeps the quarter's date, so passing $2,500 later never makes an earlier date late")]
    public void Form944YearStillRunningUsesTheQuarter()
    {
        (DateTime, decimal) q1 = (D(2026, 2, 13), 600m);

        // Before the quarter is over, the monthly date, Monday March 16; once it is over, the Form 941 date, Thursday April 30.
        Assert.Equal(D(2026, 3, 16), Irs(UsIrsDepositSchedule.Monthly, D(2026, 3, 1), true, q1)[D(2026, 2, 13)].DueDate);
        Assert.Equal(D(2026, 4, 30), Irs(UsIrsDepositSchedule.Monthly, D(2026, 4, 15), true, q1)[D(2026, 2, 13)].DueDate);

        // August's $2,000 takes the year to $2,600; the first quarter's $600 stays due April 30.
        var after = Irs(UsIrsDepositSchedule.Monthly, D(2026, 9, 1), true, q1, (D(2026, 8, 14), 2_000m));
        Assert.Equal(D(2026, 4, 30), after[D(2026, 2, 13)].DueDate);
    }

    #endregion

    #region FUTA

    private static IReadOnlyDictionary<(int Year, int Quarter), DateTime> Futa(params (int Quarter, decimal Amount)[] quarters) =>
        UsDueDates.Futa(quarters.ToDictionary(q => (2026, q.Quarter), q => q.Amount), _ => Federal.Futa.DepositThreshold, Holidays);

    [Fact(DisplayName = "FUTA: $300 in the first quarter carries, and with the second quarter's $300 passes $500, due July 31 (Pub 15 2026 p.44)")]
    public void FutaCarriesUntilItPassesFiveHundred()
    {
        var due = Futa((1, 300m), (2, 300m));

        Assert.Equal(D(2026, 7, 31), due[(2026, 1)]);
        Assert.Equal(D(2026, 7, 31), due[(2026, 2)]);
    }

    [Fact(DisplayName = "FUTA: $600 in one quarter is due the last day of the next month, April 30")]
    public void FutaOverFiveHundredIsDueAfterTheQuarter() =>
        Assert.Equal(D(2026, 4, 30), Futa((1, 600m))[(2026, 1)]);

    [Fact(DisplayName = "FUTA: exactly $500 is not over $500, so it carries to the fourth quarter's January 31, a Sunday")]
    public void FutaOfExactlyFiveHundredCarries()
    {
        Assert.Equal(D(2027, 2, 1), Futa((1, 500m))[(2026, 1)]);

        // $500.01 with the second quarter's cent is over $500.
        Assert.Equal(D(2026, 7, 31), Futa((1, 500m), (2, 0.01m))[(2026, 1)]);
    }

    [Fact(DisplayName = "FUTA: what never passes $500 is paid by the Form 940 due date, January 31 (Pub 15 2026 p.44)")]
    public void FutaLeftAtYearEndIsDueWithTheFourthQuarter()
    {
        var due = Futa((3, 100m), (4, 50m));

        Assert.Equal(D(2027, 2, 1), due[(2026, 3)]);
        Assert.Equal(D(2027, 2, 1), due[(2026, 4)]);
    }

    #endregion

    #region State and local due rules

    private static DateTime? Rule(string rule, string payDate, int? day = null, int? month = null, int? days = null, bool withReturn = false) =>
        UsDueDates.ByRule(new UsDueRule { Rule = rule, Day = day, Month = month, Days = days, QuarterEndWithReturn = withReturn },
            DateTime.Parse(payDate), Holidays);

    [Fact(DisplayName = "dayOfNextMonth: the given day of the next month, rolled; a short month ends early")]
    public void DayOfNextMonth()
    {
        Assert.Equal(D(2026, 9, 21), Rule("dayOfNextMonth", "2026-08-14", day: 20)); // September 20 is a Sunday
        Assert.Equal(D(2026, 3, 2), Rule("dayOfNextMonth", "2026-01-15", day: 30)); // no February 30: Saturday February 28, so Monday
    }

    [Fact(DisplayName = "dayOfNextMonth with the return: a quarter's last month is paid with the return, the last day of the month after")]
    public void DayOfNextMonthQuarterEndWithReturn()
    {
        Assert.Equal(D(2026, 11, 2), Rule("dayOfNextMonth", "2026-09-11", day: 15, withReturn: true)); // October 31 is a Saturday
        Assert.Equal(D(2026, 9, 15), Rule("dayOfNextMonth", "2026-08-14", day: 15, withReturn: true));
    }

    [Fact(DisplayName = "lastDayOfMonthAfterQuarter and dayOfMonthAfterQuarter")]
    public void AfterTheQuarter()
    {
        Assert.Equal(D(2026, 7, 31), Rule("lastDayOfMonthAfterQuarter", "2026-05-07")); // a Friday
        Assert.Equal(D(2026, 11, 2), Rule("lastDayOfMonthAfterQuarter", "2026-08-14")); // October 31 is a Saturday
        Assert.Equal(D(2027, 1, 25), Rule("dayOfMonthAfterQuarter", "2026-11-13", day: 25)); // a Monday
    }

    [Fact(DisplayName = "semiweeklyFederal follows the IRS semiweekly rule")]
    public void SemiweeklyFederalRule() =>
        Assert.Equal(D(2026, 1, 22), Rule("semiweeklyFederal", "2026-01-16"));

    [Fact(DisplayName = "daysAfterPayDate: calendar days after the pay date, rolled")]
    public void DaysAfterPayDate()
    {
        Assert.Equal(D(2026, 11, 27), Rule("daysAfterPayDate", "2026-11-24", days: 3)); // Friday after Thanksgiving is a business day
        Assert.Equal(D(2027, 1, 4), Rule("daysAfterPayDate", "2026-12-31", days: 3)); // Sunday January 3
    }

    [Fact(DisplayName = "businessDaysAfterPayDate: business days after the pay date, skipping holidays")]
    public void BusinessDaysAfterPayDate() =>
        Assert.Equal(D(2026, 11, 30), Rule("businessDaysAfterPayDate", "2026-11-24", days: 3)); // Thanksgiving and the weekend are skipped

    [Fact(DisplayName = "Carried: tax builds up to the minimum, and what is under at the quarter's end goes with the return")]
    public void Carried()
    {
        var due = UsDueDates.Carried(
        [
            (D(2026, 10, 2), 300m), (D(2026, 10, 16), 150m), (D(2026, 10, 16), 150m), (D(2026, 10, 30), 200m),
            (D(2026, 11, 13), 100m),
            (D(2027, 1, 8), 800m),
        ], 700m, day => day.AddDays(5), Holidays);

        Assert.Equal(D(2026, 11, 4), due[D(2026, 10, 2)]); // carried to October 30, which reaches $700
        Assert.Equal(D(2026, 11, 4), due[D(2026, 10, 16)]);
        Assert.Equal(D(2026, 11, 4), due[D(2026, 10, 30)]);
        Assert.Equal(D(2027, 2, 1), due[D(2026, 11, 13)]); // under $700 at the quarter's end; January 31 is a Sunday
        Assert.Equal(D(2027, 1, 13), due[D(2027, 1, 8)]); // a new quarter starts again from zero
    }

    [Fact(DisplayName = "annual: the given month and day of the next year, rolled")]
    public void Annual()
    {
        Assert.Equal(D(2027, 2, 1), Rule("annual", "2026-06-12", day: 31, month: 1)); // January 31, 2027 is a Sunday
        Assert.Equal(D(2027, 3, 1), Rule("annual", "2026-06-12", day: 28, month: 2)); // February 28, 2027 is a Sunday
    }

    [Fact(DisplayName = "semiMonthly: days after the half month ending the 15th or the month's last day")]
    public void SemiMonthly()
    {
        Assert.Equal(D(2026, 11, 25), Rule("semiMonthly", "2026-11-10", days: 10)); // November 15 + 10
        Assert.Equal(D(2026, 12, 10), Rule("semiMonthly", "2026-11-20", days: 10)); // November 30 + 10
        Assert.Equal(D(2027, 1, 11), Rule("semiMonthly", "2026-12-20", days: 10)); // December 31 + 10 is Sunday January 10
    }

    [Fact]
    public void AnUnknownOrBlankRuleHasNoDate()
    {
        Assert.Null(Rule("", "2026-08-14"));
        Assert.Null(Rule("whenever", "2026-08-14"));
    }

    [Theory(DisplayName = "A state frequency with no rule in the edition falls back to the matching federal date")]
    [InlineData(UsDepositFrequency.Monthly, "2026-09-15")]
    [InlineData(UsDepositFrequency.Semiweekly, "2026-08-19")]
    [InlineData(UsDepositFrequency.Quarterly, "2026-11-02")]
    [InlineData(UsDepositFrequency.Annually, "2027-02-01")]
    public void ForFrequency(UsDepositFrequency frequency, string expected) =>
        Assert.Equal(DateTime.Parse(expected), UsDueDates.ForFrequency(frequency, D(2026, 8, 14), Holidays));

    #endregion
}
