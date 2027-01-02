using ArgoBooks.Core.Services.Czech;
using Xunit;

namespace ArgoBooks.Tests.Services.Czech;

/// <summary>The public holidays of zákon č. 245/2000 Sb. and the working day a deadline moves to under § 33(4) of the Tax Code.</summary>
public class CzechHolidaysTests
{
    [Theory]
    [InlineData(2008, 3, 23)]
    [InlineData(2019, 4, 21)]
    [InlineData(2024, 3, 31)]
    [InlineData(2025, 4, 20)]
    [InlineData(2026, 4, 5)]
    [InlineData(2027, 3, 28)]
    [InlineData(2028, 4, 16)]
    [InlineData(2038, 4, 25)]
    public void EasterSunday_FallsOnTheChurchDate(int year, int month, int day)
    {
        Assert.Equal(new DateTime(year, month, day), CzechHolidays.EasterSunday(year));
    }

    [Theory]
    [InlineData(2027, 3, 26)]
    [InlineData(2027, 3, 29)]
    [InlineData(2025, 4, 18)]
    [InlineData(2025, 4, 21)]
    [InlineData(2026, 4, 3)]
    [InlineData(2026, 4, 6)]
    public void GoodFridayAndEasterMonday_AreHolidays(int year, int month, int day)
    {
        Assert.True(CzechHolidays.IsHoliday(new DateTime(year, month, day)));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(5, 1)]
    [InlineData(5, 8)]
    [InlineData(7, 5)]
    [InlineData(7, 6)]
    [InlineData(9, 28)]
    [InlineData(10, 28)]
    [InlineData(11, 17)]
    [InlineData(12, 24)]
    [InlineData(12, 25)]
    [InlineData(12, 26)]
    public void TheFixedDays_AreHolidaysEveryYear(int month, int day)
    {
        Assert.True(CzechHolidays.IsHoliday(new DateTime(2027, month, day)));
        Assert.True(CzechHolidays.IsHoliday(new DateTime(2031, month, day)));
    }

    [Theory]
    [InlineData(2027, 3, 30)]
    [InlineData(2027, 3, 25)]
    [InlineData(2027, 3, 8)]
    [InlineData(2027, 1, 16)]
    [InlineData(2027, 12, 31)]
    public void OtherDays_AreNotHolidays(int year, int month, int day)
    {
        // 8 March and 16 January are significant days under § 4, which stay working days.
        Assert.False(CzechHolidays.IsHoliday(new DateTime(year, month, day)));
    }

    [Theory]
    [InlineData("2027-01-20", "2027-01-20")]
    [InlineData("2027-02-20", "2027-02-22")]
    [InlineData("2027-12-24", "2027-12-27")]
    [InlineData("2025-04-20", "2025-04-22")]
    [InlineData("2030-04-20", "2030-04-23")]
    [InlineData("2027-03-26", "2027-03-30")]
    [InlineData("2026-12-31", "2026-12-31")]
    public void NextWorkingDayFrom_SkipsWeekendsAndHolidays(string day, string expected)
    {
        Assert.Equal(DateTime.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
            CzechHolidays.NextWorkingDayFrom(DateTime.Parse(day, System.Globalization.CultureInfo.InvariantCulture)));
    }
}
