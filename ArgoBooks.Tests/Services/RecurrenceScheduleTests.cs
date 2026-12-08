using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// Anchor-day behaviour is the reason this lives in one place: a monthly schedule that clamps in
/// February must return to its original day afterwards rather than drifting earlier for good.
/// </summary>
public class RecurrenceScheduleTests
{
    [Fact]
    public void AdvanceDate_MonthlyOnThe31st_ClampsThenReturnsToTheAnchor()
    {
        var jan = new DateTime(2026, 1, 31);

        var feb = RecurrenceSchedule.AdvanceDate(jan, Frequency.Monthly, anchorDay: 31);
        var mar = RecurrenceSchedule.AdvanceDate(feb, Frequency.Monthly, anchorDay: 31);

        Assert.Equal(new DateTime(2026, 2, 28), feb);
        Assert.Equal(new DateTime(2026, 3, 31), mar);
    }

    [Fact]
    public void AdvanceDate_WithoutAnAnchor_DriftsFromTheCurrentDay()
    {
        var feb = RecurrenceSchedule.AdvanceDate(new DateTime(2026, 1, 31), Frequency.Monthly);

        Assert.Equal(new DateTime(2026, 2, 28), feb);
        Assert.Equal(new DateTime(2026, 3, 28), RecurrenceSchedule.AdvanceDate(feb, Frequency.Monthly));
    }

    [Theory]
    [InlineData(Frequency.Weekly, 7)]
    [InlineData(Frequency.BiWeekly, 14)]
    public void AdvanceDate_ShortCadences_AddDays(Frequency frequency, int days)
    {
        var start = new DateTime(2026, 3, 4);

        Assert.Equal(start.AddDays(days), RecurrenceSchedule.AdvanceDate(start, frequency));
    }

    [Fact]
    public void AdvanceDate_Quarterly_MovesThreeMonthsKeepingTheAnchor()
    {
        var result = RecurrenceSchedule.AdvanceDate(new DateTime(2026, 1, 31), Frequency.Quarterly, anchorDay: 31);

        Assert.Equal(new DateTime(2026, 4, 30), result);
    }

    [Fact]
    public void AdvanceDate_AnnuallyFromALeapDay_ReturnsToItInTheNextLeapYear()
    {
        var date = new DateTime(2028, 2, 29);

        var next = RecurrenceSchedule.AdvanceDate(date, Frequency.Annually, anchorDay: 29);
        for (var i = 0; i < 3; i++)
            date = RecurrenceSchedule.AdvanceDate(i == 0 ? next : date, Frequency.Annually, anchorDay: 29);

        Assert.Equal(new DateTime(2029, 2, 28), next);
        Assert.Equal(new DateTime(2032, 2, 29), date);
    }

    [Fact]
    public void AdvanceDate_Annually_MovesAYear()
    {
        Assert.Equal(
            new DateTime(2027, 3, 4),
            RecurrenceSchedule.AdvanceDate(new DateTime(2026, 3, 4), Frequency.Annually));
    }

    /// <summary>
    /// Monthly rent booked through Dec 15, so Jan 15 is next. Moving the day to the 5th books
    /// January on the 5th rather than skipping to February; moving it to the 25th does not add a
    /// second December entry.
    /// </summary>
    [Theory]
    [InlineData(5, 2027, 1, 5)]
    [InlineData(25, 2027, 1, 25)]
    public void NextAfterChange_StartDayMoved_PicksUpInTheMonthOfTheOldNextDate(
        int newDay, int year, int month, int day)
    {
        var next = RecurrenceSchedule.NextAfterChange(
            new DateTime(2026, 1, 15), Frequency.Monthly, new DateTime(2027, 1, 15),
            new DateTime(2026, 1, newDay), Frequency.Monthly);

        Assert.Equal(new DateTime(year, month, day), next);
    }

    /// <summary>
    /// A yearly or quarterly schedule booked through March 2026 and due in March 2027 keeps the 2027
    /// date when it moves into February, and moving it later in March does not book 2026 again.
    /// </summary>
    [Theory]
    [InlineData(Frequency.Annually, 2027, 2, 10, 2027, 2, 10)]
    [InlineData(Frequency.Annually, 2026, 3, 20, 2027, 3, 20)]
    [InlineData(Frequency.Quarterly, 2026, 2, 10, 2026, 5, 10)]
    public void NextAfterChange_MovedIntoAnEarlierMonth_KeepsThatPeriod(
        Frequency frequency, int startYear, int startMonth, int startDay, int year, int month, int day)
    {
        var oldNext = frequency == Frequency.Annually ? new DateTime(2027, 3, 15) : new DateTime(2026, 6, 15);
        var next = RecurrenceSchedule.NextAfterChange(
            new DateTime(2026, 3, 15), frequency, oldNext, new DateTime(startYear, startMonth, startDay), frequency);

        Assert.Equal(new DateTime(year, month, day), next);
    }

    /// <summary>Weekly booked through Jan 19 goes monthly on Feb 5; monthly booked through April goes yearly next January.</summary>
    [Theory]
    [InlineData(Frequency.Weekly, 2026, 1, 26, Frequency.Monthly, 2026, 2, 5)]
    [InlineData(Frequency.Monthly, 2026, 5, 15, Frequency.Annually, 2027, 1, 15)]
    public void NextAfterChange_FrequencyChanged_FollowsTheNewCadence(
        Frequency oldFrequency, int oldYear, int oldMonth, int oldDay,
        Frequency newFrequency, int year, int month, int day)
    {
        var start = new DateTime(2026, 1, oldFrequency == Frequency.Weekly ? 5 : 15);
        var next = RecurrenceSchedule.NextAfterChange(
            start, oldFrequency, new DateTime(oldYear, oldMonth, oldDay), start, newFrequency);

        Assert.Equal(new DateTime(year, month, day), next);
    }
}
