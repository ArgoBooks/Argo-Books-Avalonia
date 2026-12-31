using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>Working days with public holidays counted (design 3.3 and 4.1), part weeks, and the days of a period someone was employed.</summary>
public class IeWorkCalendarTests
{
    [Fact]
    public void January2027_Has21WorkingDays_NewYearsDayIncluded()
    {
        Assert.Equal(21m, IeWorkCalendar.WorkingDays(new DateTime(2027, 1, 1), new DateTime(2027, 1, 31)));
        Assert.Equal(1m, IeWorkCalendar.WorkingDays(new DateTime(2027, 1, 1), new DateTime(2027, 1, 1)));
    }

    [Fact]
    public void Niamh_StartingMonday11January_IsEmployedFor15OfThem()
    {
        Assert.Equal(15m, IeWorkCalendar.EmployedWorkingDays(new DateTime(2027, 1, 1), new DateTime(2027, 1, 31), new DateTime(2027, 1, 11), null));
        Assert.Equal((new DateTime(2027, 1, 11), new DateTime(2027, 1, 31)), IeWorkCalendar.Employed(new DateTime(2027, 1, 1), new DateTime(2027, 1, 31), new DateTime(2027, 1, 11), null));
    }

    [Fact]
    public void ALeaver_IsEmployedUpToTheLastDay()
    {
        Assert.Equal(10m, IeWorkCalendar.EmployedWorkingDays(new DateTime(2027, 3, 1), new DateTime(2027, 3, 31), null, new DateTime(2027, 3, 12)));
    }

    [Fact]
    public void SomeoneWhoStartsAfterThePeriod_IsNotEmployedInIt()
    {
        Assert.Null(IeWorkCalendar.Employed(new DateTime(2027, 1, 1), new DateTime(2027, 1, 31), new DateTime(2027, 2, 1), null));
        Assert.Equal(0m, IeWorkCalendar.EmployedWorkingDays(new DateTime(2027, 1, 1), new DateTime(2027, 1, 31), new DateTime(2027, 2, 1), null));
    }

    [Theory]
    [InlineData(5, 5)]
    [InlineData(3, 3)]
    [InlineData(5.5, 5.5)]
    [InlineData(6, 6)]
    [InlineData(7, 7)]
    public void AnyWeek_HoldsTheEmployeesWorkingDays(decimal daysAWeek, decimal expected)
    {
        Assert.Equal(expected, IeWorkCalendar.WorkingDays(new DateTime(2027, 1, 23), new DateTime(2027, 1, 29), daysAWeek));
    }

    [Fact]
    public void AThreeDayWeek_SharesJanuarysWorkingDaysPerWeekday()
    {
        Assert.Equal(12.6m, IeWorkCalendar.WorkingDays(new DateTime(2027, 1, 1), new DateTime(2027, 1, 31), 3m));
    }

    [Fact]
    public void February2027_Has20WorkingDays_SaintBrigidsDayIncluded()
    {
        Assert.Equal(20m, IeWorkCalendar.WorkingDays(new DateTime(2027, 2, 1), new DateTime(2027, 2, 28)));
    }

    [Fact]
    public void ThePeriodsPublicHolidays_ComeFromTheEdition()
    {
        var march = IeWorkCalendar.PublicHolidays(new DateTime(2027, 3, 1), new DateTime(2027, 3, 31), IeTestRates.Edition2027());

        Assert.Equal([new DateTime(2027, 3, 17), new DateTime(2027, 3, 29)], march.Select(h => h.Date));
    }

    [Fact]
    public void TheLastDay_IsTheEndDateOrTheLeavingWindowsDay()
    {
        var employee = new Employee { Ie = new IeEmployee { Leaving = new IeLeaving { LastDay = new DateTime(2027, 1, 29) } } };
        Assert.Equal(new DateTime(2027, 1, 29), IeWorkCalendar.LastDay(employee));

        employee.EndDate = new DateTime(2027, 1, 28);
        Assert.Equal(new DateTime(2027, 1, 28), IeWorkCalendar.LastDay(employee));
        Assert.Null(IeWorkCalendar.LastDay(new Employee()));
    }

    [Fact]
    public void CalendarDays_CountBothEnds()
    {
        Assert.Equal(365, IeWorkCalendar.CalendarDays(new DateTime(2027, 1, 1), new DateTime(2027, 12, 31)));
        Assert.Equal(0, IeWorkCalendar.CalendarDays(new DateTime(2027, 2, 1), new DateTime(2027, 1, 31)));
    }
}
