using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Services.Payroll.Sg;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Sg;

/// <summary>Working days by work pattern against MOM's incomplete-month table, public holidays moved off the rest day, and the pay and business days built on them.</summary>
public class SgWorkCalendarTests
{
    /// <summary>MOM's public holidays for 2026 and 2027 (sg-ir8a-employment.md 13.9), on the day MOM gives them, so the tests don't depend on the built editions.</summary>
    internal static IReadOnlyList<SgPublicHoliday> Holidays(int year) => year switch
    {
        2026 =>
        [
            Holiday(2026, 1, 1, "New Year's Day"),
            Holiday(2026, 2, 17, "Chinese New Year"),
            Holiday(2026, 2, 18, "Chinese New Year"),
            Holiday(2026, 3, 21, "Hari Raya Puasa"),
            Holiday(2026, 4, 3, "Good Friday"),
            Holiday(2026, 5, 1, "Labour Day"),
            Holiday(2026, 5, 27, "Hari Raya Haji"),
            Holiday(2026, 5, 31, "Vesak Day"),
            Holiday(2026, 8, 9, "National Day"),
            Holiday(2026, 11, 8, "Deepavali"),
            Holiday(2026, 12, 25, "Christmas Day"),
        ],
        2027 =>
        [
            Holiday(2027, 1, 1, "New Year's Day"),
            Holiday(2027, 2, 6, "Chinese New Year"),
            Holiday(2027, 2, 7, "Chinese New Year"),
            Holiday(2027, 3, 10, "Hari Raya Puasa"),
            Holiday(2027, 3, 26, "Good Friday"),
            Holiday(2027, 5, 1, "Labour Day"),
            Holiday(2027, 5, 17, "Hari Raya Haji"),
            Holiday(2027, 5, 20, "Vesak Day"),
            Holiday(2027, 8, 9, "National Day"),
            Holiday(2027, 10, 28, "Deepavali"),
            Holiday(2027, 12, 25, "Christmas Day"),
        ],
        _ => throw new ArgumentOutOfRangeException(nameof(year), year, "Only 2026 and 2027 are typed in."),
    };

    private static SgPublicHoliday Holiday(int year, int month, int day, string name) => new() { Date = new DateTime(year, month, day), Name = name };

    /// <summary>MOM's incomplete-month working days table for 2026 and 2027: 5, 5½ and 6 days a week, Sunday the rest day.</summary>
    public static TheoryData<int, int, decimal, decimal, decimal> MomTable => new()
    {
        { 2026, 1, 22m, 24.5m, 27m },
        { 2026, 2, 20m, 22m, 24m },
        { 2026, 3, 22m, 24m, 26m },
        { 2026, 4, 22m, 24m, 26m },
        { 2026, 5, 21m, 23.5m, 26m },
        { 2026, 6, 22m, 24m, 26m },
        { 2026, 7, 23m, 25m, 27m },
        { 2026, 8, 21m, 23.5m, 26m },
        { 2026, 9, 22m, 24m, 26m },
        { 2026, 10, 22m, 24.5m, 27m },
        { 2026, 11, 21m, 23m, 25m },
        { 2026, 12, 23m, 25m, 27m },
        { 2027, 1, 21m, 23.5m, 26m },
        { 2027, 2, 20m, 22m, 24m },
        { 2027, 3, 23m, 25m, 27m },
        { 2027, 4, 22m, 24m, 26m },
        { 2027, 5, 21m, 23.5m, 26m },
        { 2027, 6, 22m, 24m, 26m },
        { 2027, 7, 22m, 24.5m, 27m },
        { 2027, 8, 22m, 24m, 26m },
        { 2027, 9, 22m, 24m, 26m },
        { 2027, 10, 21m, 23.5m, 26m },
        { 2027, 11, 22m, 24m, 26m },
        { 2027, 12, 23m, 25m, 27m },
    };

    [Theory]
    [MemberData(nameof(MomTable))]
    public void WorkingDaysMatchMomsTable(int year, int month, decimal fiveDays, decimal fiveAndHalfDays, decimal sixDays)
    {
        var wageMonth = new DateTime(year, month, 1);

        Assert.Equal(fiveDays, SgWorkCalendar.WorkingDays(SgWorkWeek.FiveDays, DayOfWeek.Sunday, wageMonth, Holidays(year)));
        Assert.Equal(fiveAndHalfDays, SgWorkCalendar.WorkingDays(SgWorkWeek.FiveAndHalfDays, DayOfWeek.Sunday, wageMonth, Holidays(year)));
        Assert.Equal(sixDays, SgWorkCalendar.WorkingDays(SgWorkWeek.SixDays, DayOfWeek.Sunday, wageMonth, Holidays(year)));
    }

    [Theory]
    [InlineData(2026)]
    [InlineData(2027)]
    public void YearTotalsMatchMomsTable(int year)
    {
        decimal Year(SgWorkWeek week) => Enumerable.Range(1, 12)
            .Sum(month => SgWorkCalendar.WorkingDays(week, DayOfWeek.Sunday, new DateTime(year, month, 1), Holidays(year)));

        Assert.Equal(261m, Year(SgWorkWeek.FiveDays));
        Assert.Equal(287m, Year(SgWorkWeek.FiveAndHalfDays));
        Assert.Equal(313m, Year(SgWorkWeek.SixDays));
    }

    [Fact]
    public void WorkingDaysOnTheMonthAnyDayInItIsGiven()
    {
        Assert.Equal(23m, SgWorkCalendar.WorkingDays(SgWorkWeek.FiveDays, DayOfWeek.Sunday, new DateTime(2026, 12, 31), Holidays(2026)));
    }

    [Theory]
    [InlineData(SgWorkWeek.FiveDays, 5.0)]
    [InlineData(SgWorkWeek.FiveAndHalfDays, 5.5)]
    [InlineData(SgWorkWeek.SixDays, 6.0)]
    public void DaysAWeek(SgWorkWeek week, double expected)
    {
        Assert.Equal((decimal)expected, SgWorkCalendar.DaysAWeek(week));
    }

    [Fact]
    public void HolidayOnTheRestDayMovesToTheNextWorkingDayAndTheCountIsUnchanged()
    {
        IReadOnlyList<SgPublicHoliday> holidays = Holidays(2026);

        Assert.True(SgWorkCalendar.IsHoliday(SgWorkWeek.FiveDays, DayOfWeek.Sunday, new DateTime(2026, 8, 10), holidays));
        Assert.False(SgWorkCalendar.IsHoliday(SgWorkWeek.FiveDays, DayOfWeek.Sunday, new DateTime(2026, 8, 9), holidays));
        Assert.False(SgWorkCalendar.IsHoliday(SgWorkWeek.FiveDays, DayOfWeek.Sunday, new DateTime(2026, 8, 11), holidays));
        Assert.Equal(21m, SgWorkCalendar.WorkingDays(SgWorkWeek.FiveDays, DayOfWeek.Sunday, new DateTime(2026, 8, 1), holidays));
        Assert.Equal(21m, SgWorkCalendar.WorkingDays(SgWorkWeek.FiveDays, DayOfWeek.Sunday, new DateTime(2026, 8, 1), []));
    }

    [Fact]
    public void HolidayOnTheNonWorkingSaturdayOfAFiveDayWeekDoesNotMove()
    {
        IReadOnlyList<SgPublicHoliday> holidays = Holidays(2027);

        Assert.False(SgWorkCalendar.IsHoliday(SgWorkWeek.FiveDays, DayOfWeek.Sunday, new DateTime(2027, 2, 6), holidays));
        Assert.True(SgWorkCalendar.IsHoliday(SgWorkWeek.FiveDays, DayOfWeek.Sunday, new DateTime(2027, 2, 8), holidays));
        Assert.False(SgWorkCalendar.IsHoliday(SgWorkWeek.FiveDays, DayOfWeek.Sunday, new DateTime(2027, 2, 9), holidays));
        Assert.True(SgWorkCalendar.IsHoliday(SgWorkWeek.FiveAndHalfDays, DayOfWeek.Sunday, new DateTime(2027, 2, 6), holidays));
    }

    [Fact]
    public void RizalsFebruary2027HasTwentyFourWorkingDaysAndTwentyThreeToTheTwentySixth()
    {
        IReadOnlyList<SgPublicHoliday> holidays = Holidays(2027);

        Assert.Equal(24m, SgWorkCalendar.WorkingDays(SgWorkWeek.SixDays, DayOfWeek.Sunday, new DateTime(2027, 2, 1), holidays));
        Assert.Equal(23m, SgWorkCalendar.WorkingDaysBetween(SgWorkWeek.SixDays, DayOfWeek.Sunday, new DateTime(2027, 2, 1), new DateTime(2027, 2, 26), holidays));
        Assert.True(SgWorkCalendar.IsHoliday(SgWorkWeek.SixDays, DayOfWeek.Sunday, new DateTime(2027, 2, 6), holidays));
        Assert.False(SgWorkCalendar.IsHoliday(SgWorkWeek.SixDays, DayOfWeek.Sunday, new DateTime(2027, 2, 7), holidays));
        Assert.True(SgWorkCalendar.IsHoliday(SgWorkWeek.SixDays, DayOfWeek.Sunday, new DateTime(2027, 2, 8), holidays));
    }

    [Fact]
    public void HolidayOnARestDayThatIsNotSundayMovesToTheNextWorkingDay()
    {
        Assert.True(SgWorkCalendar.IsHoliday(SgWorkWeek.SixDays, DayOfWeek.Saturday, new DateTime(2027, 12, 26), Holidays(2027)));
        Assert.False(SgWorkCalendar.IsHoliday(SgWorkWeek.SixDays, DayOfWeek.Saturday, new DateTime(2027, 12, 27), Holidays(2027)));
    }

    [Fact]
    public void HolidayMovedOffTheRestDaySkipsADayThatIsAlreadyAHoliday()
    {
        IReadOnlyList<SgPublicHoliday> holidays = Holidays(2027);

        Assert.True(SgWorkCalendar.IsHoliday(SgWorkWeek.SixDays, DayOfWeek.Saturday, new DateTime(2027, 2, 7), holidays));
        Assert.True(SgWorkCalendar.IsHoliday(SgWorkWeek.SixDays, DayOfWeek.Saturday, new DateTime(2027, 2, 8), holidays));
        Assert.False(SgWorkCalendar.IsHoliday(SgWorkWeek.SixDays, DayOfWeek.Saturday, new DateTime(2027, 2, 9), holidays));
    }

    [Fact]
    public void JoiningOnTuesdayFifteenthDecember2026GivesThirteenOfTwentyThreeDays()
    {
        IReadOnlyList<SgPublicHoliday> holidays = Holidays(2026);

        Assert.Equal(23m, SgWorkCalendar.WorkingDays(SgWorkWeek.FiveDays, DayOfWeek.Sunday, new DateTime(2026, 12, 1), holidays));
        Assert.Equal(13m, SgWorkCalendar.WorkingDaysBetween(SgWorkWeek.FiveDays, DayOfWeek.Sunday, new DateTime(2026, 12, 15), new DateTime(2026, 12, 31), holidays));
    }

    [Fact]
    public void WorkingDaysBetweenCountsTheHalfDayAndNothingWhenTheDatesAreBackwards()
    {
        IReadOnlyList<SgPublicHoliday> holidays = Holidays(2026);

        Assert.Equal(5.5m, SgWorkCalendar.WorkingDaysBetween(SgWorkWeek.FiveAndHalfDays, DayOfWeek.Sunday, new DateTime(2026, 12, 7), new DateTime(2026, 12, 13), holidays));
        Assert.Equal(1m, SgWorkCalendar.WorkingDaysBetween(SgWorkWeek.FiveDays, DayOfWeek.Sunday, new DateTime(2026, 12, 25), new DateTime(2026, 12, 25), holidays));
        Assert.Equal(0m, SgWorkCalendar.WorkingDaysBetween(SgWorkWeek.FiveDays, DayOfWeek.Sunday, new DateTime(2026, 12, 31), new DateTime(2026, 12, 1), holidays));
    }

    [Fact]
    public void LastWorkingDayOfDecember2026OnFiveDaysIsThursdayThirtyFirst()
    {
        DateTime last = SgWorkCalendar.LastWorkingDay(SgWorkWeek.FiveDays, DayOfWeek.Sunday, new DateTime(2026, 12, 1), Holidays(2026));

        Assert.Equal(new DateTime(2026, 12, 31), last);
        Assert.Equal(DayOfWeek.Thursday, last.DayOfWeek);
    }

    [Theory]
    [InlineData(SgWorkWeek.FiveDays, DayOfWeek.Sunday, 2027, 1, 29)]
    [InlineData(SgWorkWeek.SixDays, DayOfWeek.Sunday, 2027, 1, 30)]
    [InlineData(SgWorkWeek.FiveAndHalfDays, DayOfWeek.Sunday, 2026, 5, 30)]
    [InlineData(SgWorkWeek.FiveDays, DayOfWeek.Sunday, 2026, 5, 29)]
    [InlineData(SgWorkWeek.SixDays, DayOfWeek.Monday, 2026, 5, 30)]
    [InlineData(SgWorkWeek.FiveDays, DayOfWeek.Monday, 2026, 5, 29)]
    public void LastWorkingDaySkipsTheRestDayTheDayOffAndAHoliday(SgWorkWeek week, DayOfWeek restDay, int year, int month, int expectedDay)
    {
        DateTime last = SgWorkCalendar.LastWorkingDay(week, restDay, new DateTime(year, month, 1), Holidays(year));

        Assert.Equal(new DateTime(year, month, expectedDay), last);
    }

    [Theory]
    [InlineData(2026, 2, 14, 2026, 2, 16)]
    [InlineData(2026, 6, 14, 2026, 6, 15)]
    [InlineData(2026, 2, 17, 2026, 2, 19)]
    [InlineData(2026, 8, 9, 2026, 8, 11)]
    [InlineData(2026, 12, 25, 2026, 12, 28)]
    [InlineData(2026, 12, 31, 2026, 12, 31)]
    [InlineData(2027, 1, 14, 2027, 1, 14)]
    [InlineData(2027, 2, 6, 2027, 2, 9)]
    public void NextBusinessDayIsMondayToFridayAndNotAHoliday(int year, int month, int day, int expectedYear, int expectedMonth, int expectedDay)
    {
        DateTime next = SgWorkCalendar.NextBusinessDay(new DateTime(year, month, day), Holidays(year));

        Assert.Equal(new DateTime(expectedYear, expectedMonth, expectedDay), next);
    }
}
