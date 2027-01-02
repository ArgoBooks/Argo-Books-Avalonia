using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Ie.IeTaxTestRpns;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>Irish tax weeks and months, the year's pay days, week 53 and period figures, against TDM 42-04-35A and the design's sample company.</summary>
public class IePeriodsTests
{
    [Theory]
    [InlineData(2027, 1, 1, 1)]
    [InlineData(2027, 1, 7, 1)]
    [InlineData(2027, 1, 8, 2)]
    [InlineData(2027, 1, 29, 5)]
    [InlineData(2027, 12, 24, 52)]
    [InlineData(2027, 12, 30, 52)]
    [InlineData(2027, 12, 31, 53)]
    [InlineData(2028, 12, 29, 52)]
    [InlineData(2028, 12, 30, 53)]
    [InlineData(2028, 12, 31, 53)]
    public void TaxWeeksRunSevenDaysFromTheFirstOfJanuary(int year, int month, int day, int week)
    {
        Assert.Equal(week, IePeriods.TaxWeek(new DateTime(year, month, day)));
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 2)]
    [InlineData(3, 4)]
    [InlineData(51, 52)]
    [InlineData(52, 52)]
    public void FortnightlyPayGoesByTheEvenWeekEndingItsFortnight(int payWeek, int figuresWeek)
    {
        Assert.Equal(figuresWeek, IePeriods.WeekNumber(PayFrequency.Biweekly, Week(payWeek)));
    }

    [Theory]
    [InlineData(1, 4)]
    [InlineData(4, 4)]
    [InlineData(5, 8)]
    [InlineData(49, 52)]
    public void FourWeeklyPayGoesByTheLastWeekOfItsBlock(int payWeek, int figuresWeek)
    {
        Assert.Equal(figuresWeek, IePeriods.WeekNumber(PayFrequency.FourWeekly, Week(payWeek)));
    }

    [Fact]
    public void WeeklyAndMonthlyPayGoByThePayDatesWeekAndMonth()
    {
        IePayPeriod week5 = Weekly(5);
        IePayPeriod january = Monthly(1);

        Assert.Equal((5, 5, 5, 1), (week5.WeekNumber, week5.PeriodNumber, week5.CumulativeUnits, week5.UnitsPerPeriod));
        Assert.Equal((new DateTime(2027, 1, 29), 1, 1, 12), (january.NormalPayDay, january.PeriodNumber, january.CumulativeUnits, january.PeriodsInYear));
    }

    [Fact]
    public void APayDayBroughtForwardKeepsItsNormalWeek()
    {
        IePayPeriod thursday = IePeriods.For(PayFrequency.Weekly, new DateTime(2027, 1, 7), WeeklyFridays, LongServing);

        Assert.Equal((new DateTime(2027, 1, 8), 2), (thursday.NormalPayDay, thursday.WeekNumber));
    }

    [Fact]
    public void Week1MoneyReleasedOnNewYearsEveIsWeek1OfTheNewYear()
    {
        IePayPeriod week1 = IePeriods.For(PayFrequency.Weekly, new DateTime(2026, 12, 31), WeeklyFridays, LongServing);

        Assert.Equal((2027, new DateTime(2027, 1, 1), 1, 1), (week1.TaxYear, week1.NormalPayDay, week1.WeekNumber, week1.PeriodNumber));
        Assert.False(week1.IsExtraPayDay);
    }

    [Fact]
    public void AFridayWeeklyPayrollHas53PayDaysIn2027()
    {
        IReadOnlyList<DateTime> fridays = IePeriods.PayDays(PayFrequency.Weekly, 2027, DayOfWeek.Friday);
        IReadOnlyList<DateTime> thursdays = IePeriods.PayDays(PayFrequency.Weekly, 2027, DayOfWeek.Thursday);

        Assert.Equal((53, new DateTime(2027, 1, 1), new DateTime(2027, 12, 31)), (fridays.Count, fridays[0], fridays[^1]));
        Assert.Equal((52, new DateTime(2027, 12, 30)), (thursdays.Count, thursdays[^1]));
    }

    [Fact]
    public void Week53In2027FallsOnFriday31December()
    {
        IePayPeriod period = Weekly(53);

        Assert.Equal(new DateTime(2027, 12, 31), period.NormalPayDay);
        Assert.Equal((53, 53, 53, 52), (period.TaxWeek, period.PeriodNumber, period.PeriodsInYear, period.CumulativeUnits));
        Assert.True(period.IsExtraPayDay);
        Assert.True(period.IsWeek53);
        Assert.False(Weekly(52).IsExtraPayDay);
    }

    [Fact]
    public void Week53NeedsEmploymentSinceTheYearsFirstPayDay()
    {
        Assert.True(Weekly(53, new DateTime(2027, 1, 1)).IsWeek53);

        IePayPeriod joiner = Weekly(53, new DateTime(2027, 1, 11));

        Assert.True(joiner.IsExtraPayDay);
        Assert.False(joiner.IsWeek53);
    }

    [Fact]
    public void Week53IsNotDueWhenThePayDayWasChangedThisYearOrLast()
    {
        IePayPeriod period = IePeriods.For(PayFrequency.Weekly, new DateTime(2027, 12, 31), WeeklyFridays, LongServing, payDayChanged: true);

        Assert.True(period.IsExtraPayDay);
        Assert.False(period.IsWeek53);
    }

    [Fact]
    public void AOneOffPaymentOn31DecemberOffTheScheduleIsNotWeek53()
    {
        IePayDays fortnights = new() { Frequency = PayFrequency.Biweekly, On = true, FirstPayDate = new DateTime(2027, 1, 8) };

        IePayPeriod period = IePeriods.For(PayFrequency.Biweekly, new DateTime(2027, 12, 31), fortnights, LongServing);

        Assert.Equal(26, period.PeriodsInYear);
        Assert.False(period.IsExtraPayDay);
    }

    [Fact]
    public void AFortnightlyPayrollPayingOn1JanuaryHasFortnight27()
    {
        IePayDays fortnights = new() { Frequency = PayFrequency.Biweekly, On = true, FirstPayDate = new DateTime(2026, 12, 18) };

        IePayPeriod period = IePeriods.For(PayFrequency.Biweekly, new DateTime(2027, 12, 31), fortnights, LongServing);

        Assert.Equal(new DateTime(2027, 1, 1), IePeriods.PayDays(PayFrequency.Biweekly, 2027, DayOfWeek.Friday, fortnights.FirstPayDate)[0]);
        Assert.Equal((27, 27, 54, 52), (period.PeriodsInYear, period.PeriodNumber, period.WeekNumber, period.CumulativeUnits));
        Assert.True(period.IsWeek53);
    }

    [Fact]
    public void AFourWeeklyPayrollPayingOn1JanuaryHasPeriod14()
    {
        IePayDays blocks = new() { Frequency = PayFrequency.FourWeekly, On = true, FirstPayDate = new DateTime(2027, 1, 1) };

        IePayPeriod period = IePeriods.For(PayFrequency.FourWeekly, new DateTime(2027, 12, 31), blocks, LongServing);

        Assert.Equal((14, 14, 56, 4), (period.PeriodsInYear, period.PeriodNumber, period.WeekNumber, period.UnitsPerPeriod));
        Assert.True(period.IsWeek53);
        Assert.Equal(13, IePeriods.PeriodsInYear(PayFrequency.FourWeekly, 2027, DayOfWeek.Friday, new DateTime(2027, 1, 8)));
    }

    [Fact]
    public void InALeapYearWeek53Is30Or31December()
    {
        Assert.Equal(53, IePeriods.PeriodsInYear(PayFrequency.Weekly, 2028, DayOfWeek.Saturday));
        Assert.Equal(53, IePeriods.PeriodsInYear(PayFrequency.Weekly, 2028, DayOfWeek.Sunday));
        Assert.Equal(52, IePeriods.PeriodsInYear(PayFrequency.Weekly, 2028, DayOfWeek.Friday));
        Assert.True(IePeriods.IsExtraPayDay(PayFrequency.Weekly, new DateTime(2028, 12, 30), DayOfWeek.Saturday));
    }

    [Fact]
    public void MonthlyPayNeverHasAThirteenthPeriod()
    {
        IePayPeriod december = Monthly(12);

        Assert.Equal((12, 12, false, false), (december.PeriodNumber, december.PeriodsInYear, december.IsExtraPayDay, december.IsWeek53));
    }

    [Fact]
    public void PeriodFiguresAreRoundedUpToTheCent()
    {
        Assert.Equal(81.74m, IePeriods.Unit(4_250m, PayFrequency.Weekly, IePeriodRounding.Up));
        Assert.Equal(894.24m, IePeriods.Unit(46_500m, PayFrequency.Weekly, IePeriodRounding.Up));
        Assert.Equal(231.00m, IePeriods.Unit(12_012m, PayFrequency.Weekly, IePeriodRounding.Up));
        Assert.Equal(582.70m, IePeriods.Unit(30_300m, PayFrequency.Weekly, IePeriodRounding.Up));
        Assert.Equal(1_347.00m, IePeriods.Unit(70_044m, PayFrequency.Weekly, IePeriodRounding.Up));
        Assert.Equal(354.17m, IePeriods.Unit(4_250m, PayFrequency.Monthly, IePeriodRounding.Up));
        Assert.Equal(3_875.00m, IePeriods.Unit(46_500m, PayFrequency.Monthly, IePeriodRounding.Up));
        Assert.Equal(2_525.00m, IePeriods.Unit(30_300m, PayFrequency.Monthly, IePeriodRounding.Up));
    }

    [Fact]
    public void NearestCentRoundingGivesRevenuesWebFigures()
    {
        Assert.Equal(81.73m, IePeriods.Unit(4_250m, PayFrequency.Weekly, IePeriodRounding.Nearest));
        Assert.Equal(894.23m, IePeriods.Unit(46_500m, PayFrequency.Weekly, IePeriodRounding.Nearest));
        Assert.Equal(582.69m, IePeriods.Unit(30_300m, PayFrequency.Weekly, IePeriodRounding.Nearest));
    }

    [Fact]
    public void FortnightlyAndFourWeeklyFiguresAreTwoAndFourRoundedWeeks()
    {
        Assert.Equal(163.48m, IePeriods.PeriodFigure(4_250m, PayFrequency.Biweekly, IePeriodRounding.Up));
        Assert.Equal(1_788.48m, IePeriods.PeriodFigure(46_500m, PayFrequency.Biweekly, IePeriodRounding.Up));
        Assert.Equal(326.96m, IePeriods.PeriodFigure(4_250m, PayFrequency.FourWeekly, IePeriodRounding.Up));
        Assert.Equal(354.17m, IePeriods.PeriodFigure(4_250m, PayFrequency.Monthly, IePeriodRounding.Up));
    }

    [Fact]
    public void CumulativeFiguresArePeriodsTimesTheRoundedFigure()
    {
        Assert.Equal(408.70m, IePeriods.Cumulative(4_250m, PayFrequency.Weekly, 5, IePeriodRounding.Up));
        Assert.Equal(4_471.20m, IePeriods.Cumulative(46_500m, PayFrequency.Weekly, 5, IePeriodRounding.Up));
        Assert.Equal(2_913.50m, IePeriods.Cumulative(30_300m, PayFrequency.Weekly, 5, IePeriodRounding.Up));
        Assert.Equal(1_000.02m, IePeriods.Cumulative(4_000m, PayFrequency.Monthly, 3, IePeriodRounding.Up));
        Assert.Equal(11_000.01m, IePeriods.Cumulative(44_000m, PayFrequency.Monthly, 3, IePeriodRounding.Up));
    }

    [Fact]
    public void EmergencyWeeksCountFromTheStartDate()
    {
        DateTime week10Start = new(2027, 3, 8);

        Assert.Equal(10, IePeriods.TaxWeek(week10Start));
        Assert.Equal(2, Weekly(11, week10Start).EmploymentPeriod);
        Assert.Equal(4, Weekly(13, week10Start).EmploymentPeriod);
        Assert.Equal(5, Weekly(14, week10Start).EmploymentPeriod);
        Assert.Equal(19, Weekly(28, week10Start).EmploymentPeriod);
    }

    [Fact]
    public void AnEmploymentFromAnEarlierYearCountsFrom1January()
    {
        Assert.Equal(2, Weekly(2).EmploymentPeriod);
    }

    [Fact]
    public void EmergencyFortnightsAndMonthsCountFromTheStartDate()
    {
        IePayDays fortnights = new() { Frequency = PayFrequency.Biweekly, On = true, FirstPayDate = new DateTime(2027, 1, 1) };
        DateTime start = new(2027, 1, 1);

        Assert.Equal(2, IePeriods.For(PayFrequency.Biweekly, Week(3), fortnights, start).EmploymentPeriod);
        Assert.Equal(3, IePeriods.For(PayFrequency.Biweekly, Week(5), fortnights, start).EmploymentPeriod);
        Assert.Equal(1, Monthly(1, new DateTime(2027, 1, 11)).EmploymentPeriod);
        Assert.Equal(2, Monthly(2, new DateTime(2027, 1, 11)).EmploymentPeriod);
    }

    [Fact]
    public void HolidayWeeksBecomeWeeksOrWholeMonths()
    {
        Assert.Equal(2, IePeriods.AdvanceUnits(PayFrequency.Weekly, 2m));
        Assert.Equal(2, IePeriods.AdvanceUnits(PayFrequency.Biweekly, 2m));
        Assert.Equal(1, IePeriods.AdvanceUnits(PayFrequency.Monthly, 4m));
        Assert.Equal(0, IePeriods.AdvanceUnits(PayFrequency.Monthly, 2m));
        Assert.Equal(0, IePeriods.AdvanceUnits(PayFrequency.Weekly, 0m));
    }

    [Fact]
    public void ALineWithHolidayPayInAdvanceUsedTheWeeksItCovers()
    {
        IePayLine line = new()
        {
            Frequency = PayFrequency.Weekly,
            WeekNumber = 10,
            PeriodNumber = 10,
            OtherPay = [new IeOtherPayItem { Kind = IeOtherPayKind.HolidayPayInAdvance, Amount = 1_300m, Weeks = 2m }],
        };

        Assert.Equal(12, IePeriods.UnitsUsed(line));

        line.IsFinal = true;
        Assert.Equal(10, IePeriods.UnitsUsed(line));
    }

    [Fact]
    public void TwiceMonthlyPayIsNotIrish()
    {
        Assert.Throws<NotSupportedException>(() => IePeriods.For(PayFrequency.SemiMonthly, new DateTime(2027, 1, 15), null, LongServing));
    }
}
