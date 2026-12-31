using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>The PRSI year's contribution weeks and the insurable weeks a pay counts, as SW14 and the PRSI Employer Guide define them.</summary>
public class IePrsiWeeksTests
{
    [Fact]
    public void The2027PrsiYearHas53WeeksFromFriday1January()
    {
        IReadOnlyList<DateTime> starts = IePrsiWeeks.WeekStarts(2027);

        Assert.Equal(53, starts.Count);
        Assert.Equal(new DateTime(2027, 1, 1), starts[0]);
        Assert.Equal(new DateTime(2027, 1, 29), starts[4]);
        Assert.Equal(new DateTime(2027, 12, 31), starts[^1]);
        Assert.All(starts, s => Assert.Equal(DayOfWeek.Friday, s.DayOfWeek));
    }

    [Fact]
    public void ALeapYearsWeek53HasTwoDays()
    {
        IReadOnlyList<DateTime> starts = IePrsiWeeks.WeekStarts(2028);

        Assert.Equal((53, new DateTime(2028, 12, 30)), (starts.Count, starts[^1]));
        Assert.Equal(new DateTime(2028, 12, 31), IePrsiWeeks.WeekEnd(new DateTime(2028, 12, 30)));
    }

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(1, 7, 1)]
    [InlineData(1, 8, 2)]
    [InlineData(1, 29, 5)]
    [InlineData(12, 30, 52)]
    [InlineData(12, 31, 53)]
    public void EachDayFallsInItsPrsiWeek(int month, int day, int week)
    {
        Assert.Equal(week, IePrsiWeeks.WeekNumber(new DateTime(2027, month, day)));
    }

    [Fact]
    public void AWeekRunsSevenDaysAndTheLastStopsAtTheYearEnd()
    {
        Assert.Equal((new DateTime(2027, 1, 29), new DateTime(2027, 2, 4)), (IePrsiWeeks.WeekStart(new DateTime(2027, 2, 2)), IePrsiWeeks.WeekEnd(new DateTime(2027, 2, 2))));
        Assert.Equal(new DateTime(2027, 12, 31), IePrsiWeeks.WeekEnd(new DateTime(2027, 12, 31)));
    }

    [Theory]
    [InlineData(1, 5)]
    [InlineData(2, 4)]
    [InlineData(3, 4)]
    [InlineData(4, 5)]
    [InlineData(10, 5)]
    [InlineData(12, 5)]
    public void AMonthCountsThePrsiWeeksThatBeginInIt(int month, int weeks)
    {
        Assert.Equal(weeks, IePrsiWeeks.InMonth(2027, month));
    }

    [Fact]
    public void TheMonthsOf2027CountEveryWeekOnce()
    {
        Assert.Equal(53, Enumerable.Range(1, 12).Sum(m => IePrsiWeeks.InMonth(2027, m)));
    }

    [Fact]
    public void NiamhStartingOn11JanuaryHasFourWeeks()
    {
        Assert.Equal(4, IePrsiWeeks.InMonth(2027, 1, new DateTime(2027, 1, 11)));
    }

    [Theory]
    [InlineData(15, 3)]
    [InlineData(14, 2)]
    [InlineData(1, 1)]
    public void ALeaverCountsTheWeeksUpToTheLastDay(int lastDay, int weeks)
    {
        Assert.Equal(weeks, IePrsiWeeks.InMonth(2027, 1, null, new DateTime(2027, 1, lastDay)));
    }

    [Fact]
    public void AStartInAWeekThatBeganTheMonthBeforeCountsThatWeek()
    {
        // Tuesday 2 February is in the week that began on Friday 29 January, which no January pay counted.
        Assert.Equal(5, IePrsiWeeks.InMonth(2027, 2, new DateTime(2027, 2, 2)));
        Assert.Equal(1, IePrsiWeeks.InMonth(2027, 2, new DateTime(2027, 2, 2), new DateTime(2027, 2, 3)));
    }

    [Fact]
    public void AStartInTheMonthsLastWeekCountsItOnlyOnce()
    {
        var start = new DateTime(2027, 1, 29);

        Assert.Equal((1, 4), (IePrsiWeeks.InMonth(2027, 1, start), IePrsiWeeks.InMonth(2027, 2, start)));
    }

    [Fact]
    public void AMonthOutsideTheEmploymentHasNoWeeks()
    {
        Assert.Equal(0, IePrsiWeeks.InMonth(2027, 2, null, new DateTime(2027, 1, 20)));
        Assert.Equal(0, IePrsiWeeks.InMonth(2027, 2, new DateTime(2027, 3, 10)));
    }

    [Theory]
    [InlineData(PayFrequency.Weekly, 1)]
    [InlineData(PayFrequency.Biweekly, 2)]
    [InlineData(PayFrequency.FourWeekly, 4)]
    [InlineData(PayFrequency.Monthly, 5)]
    public void APeriodsInsurableWeeksComeFromItsFrequency(PayFrequency frequency, int weeks)
    {
        Assert.Equal(weeks, IePrsiWeeks.InPeriod(IeTestRates.Edition2027().Prsi, frequency, new DateTime(2027, 1, 29)));
    }

    [Fact]
    public void AMonthlyPeriodCountsFromTheStartDate()
    {
        Assert.Equal(4, IePrsiWeeks.InPeriod(IeTestRates.Edition2027().Prsi, PayFrequency.Monthly, new DateTime(2027, 1, 29), new DateTime(2027, 1, 11)));
    }

    [Fact]
    public void AFrequencyIrishPayrollDoesntRunIsRefused()
    {
        Assert.Throws<ArgumentException>(() => IePrsiWeeks.InPeriod(IeTestRates.Edition2027().Prsi, PayFrequency.SemiMonthly, new DateTime(2027, 1, 29)));
    }
}
