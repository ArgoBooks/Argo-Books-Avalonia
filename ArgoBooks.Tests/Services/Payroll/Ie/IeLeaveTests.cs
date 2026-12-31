using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Ie.IePayStaff;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>Annual leave (design 8.2, the holiday pay regulations): the entitlement, the leave year, days taken, the untaken days on leaving and the day's pay.</summary>
public class IeLeaveTests
{
    private static IeWageRates Wages => IeTestRates.Edition2027().Wages;

    private static IeDatedLine Holiday(DateTime payDate, decimal weeks = 0m, decimal days = 0m) =>
        new(payDate, new IePayLine { OtherPay = [new IeOtherPayItem { Kind = IeOtherPayKind.HolidayPayInAdvance, Weeks = weeks, Days = days }] });

    [Fact]
    public void TheEntitlement_IsFourWorkingWeeksUnlessTheEmployeeWindowSaysOtherwise()
    {
        Assert.Equal(20m, IeLeave.Entitlement(Siobhan().Ie, Wages));
        Assert.Equal(12m, IeLeave.Entitlement(Darragh().Ie, Wages));
        Assert.Equal(25m, IeLeave.Entitlement(new IeEmployee { AnnualLeaveDays = 25m }, Wages));
        Assert.Equal(20m, IeLeave.Entitlement(null, Wages));
    }

    [Fact]
    public void TheLeaveYear_IsTheCalendarYearOrAprilToMarch()
    {
        Assert.Equal((new DateTime(2027, 1, 1), new DateTime(2027, 12, 31)), IeLeave.LeaveYear(IeLeaveYear.Calendar, new DateTime(2027, 1, 29)));
        Assert.Equal((new DateTime(2026, 4, 1), new DateTime(2027, 3, 31)), IeLeave.LeaveYear(IeLeaveYear.AprilToMarch, new DateTime(2027, 1, 29)));
        Assert.Equal((new DateTime(2027, 4, 1), new DateTime(2028, 3, 31)), IeLeave.LeaveYear(IeLeaveYear.AprilToMarch, new DateTime(2027, 4, 1)));
    }

    [Fact]
    public void Tomas_ThreeDaysAt112_Is336()
    {
        decimal rate = IeLeave.DailyRate(Tomas(), new DateTime(2027, 1, 29), []);

        Assert.Equal((560.00m, 112.00m), (IeLeave.WeekPay(Tomas(), new DateTime(2027, 1, 29), []), rate));
        Assert.Equal(1, IeLeave.WeeksCovered(3m, 5m));
    }

    [Fact]
    public void TheUntakenDays_AreTheEntitlementForTheDaysEmployed_LessTheDaysTaken_ToTheHalfDay()
    {
        Employee tomas = Tomas();
        tomas.Ie!.LeaveYear = IeLeaveYear.AprilToMarch;
        IeDatedLine[] lines =
        [
            Holiday(new DateTime(2026, 3, 27), weeks: 1m),
            Holiday(new DateTime(2026, 7, 10), weeks: 2m),
            Holiday(new DateTime(2026, 12, 18), days: 3.5m),
        ];

        IeLeaveBalance balance = IeLeave.Balance(tomas, new DateTime(2027, 1, 29), lines, Wages);

        // 20 days for 304 of the leave year's 365 days is 16.66, less 13.5 taken, rounds to 3.
        Assert.Equal((new DateTime(2026, 4, 1), new DateTime(2027, 3, 31), 20m, 13.5m), (balance.YearStart, balance.YearEnd, balance.Entitlement, balance.Taken));
        Assert.Equal(16.66m, Math.Round(balance.Earned, 2));
        Assert.Equal(3m, balance.Untaken);
    }

    [Fact]
    public void ANewStarter_EarnsFromTheStartDate()
    {
        IeLeaveBalance balance = IeLeave.Balance(Niamh(), new DateTime(2027, 6, 30), [], Wages);

        // 11 January to 30 June is 171 days: 20 x 171 / 365 = 9.37, which rounds to 9.5.
        Assert.Equal(9.37m, Math.Round(balance.Earned, 2));
        Assert.Equal(9.5m, balance.Untaken);
    }

    [Fact]
    public void MoreTakenThanEarned_LeavesNothingToPay()
    {
        IeLeaveBalance balance = IeLeave.Balance(Siobhan(), new DateTime(2027, 2, 26), [Holiday(new DateTime(2027, 2, 5), weeks: 2m)], Wages);

        Assert.Equal(10m, balance.Taken);
        Assert.Equal(0m, balance.Untaken);
    }

    [Theory]
    [InlineData(3.16, 3)]
    [InlineData(3.25, 3.5)]
    [InlineData(3.74, 3.5)]
    [InlineData(3.75, 4)]
    public void RoundToHalfDay_TakesTheNearestHalf(decimal days, decimal expected)
    {
        Assert.Equal(expected, IeLeave.RoundToHalfDay(days));
    }

    [Fact]
    public void DaysTaken_AreTheItemsDays_OrTheirWeeksOfWorkingDays()
    {
        var line = new IePayLine
        {
            OtherPay =
            [
                new IeOtherPayItem { Kind = IeOtherPayKind.HolidayPayInAdvance, Weeks = 1m },
                new IeOtherPayItem { Kind = IeOtherPayKind.HolidayPayInAdvance, Weeks = 1m, Days = 2m },
                new IeOtherPayItem { Kind = IeOtherPayKind.Bonus, Days = 9m },
            ],
        };

        Assert.Equal(5m, IeLeave.DaysTaken(line, 3m));
    }

    [Fact]
    public void VaryingPay_TakesTheAverageWeekOfThe13WeeksBefore_WithoutOvertime()
    {
        Employee casual = Darragh();
        casual.Ie!.ContractedHoursPerWeek = null;
        DateTime day = new(2027, 4, 9);
        var earlier = Enumerable.Range(1, 13)
            .Select(w => Paid(day.AddDays(-7 * w), (IePayItemKind.Hours, 250m), (IePayItemKind.Commission, 13m), (IePayItemKind.Overtime, 80m)))
            .ToList();

        Assert.Equal(263.00m, IeLeave.WeekPay(casual, day, earlier));
        Assert.Equal(87.67m, IeLeave.DailyRate(casual, day, earlier));
    }

    [Fact]
    public void APublicHolidayNotWorked_IsAFifthOfAWeek_ButNoMoreThanADay()
    {
        Assert.Equal(74.40m, IeLeave.PublicHolidayDayPay(372m, 3m));
        Assert.Equal(130.00m, IeLeave.PublicHolidayDayPay(650m, 5m));
        Assert.Equal(100.00m, IeLeave.PublicHolidayDayPay(600m, 6m));
    }

    [Theory]
    [InlineData(3, 5, 1)]
    [InlineData(5, 5, 1)]
    [InlineData(7, 5, 2)]
    [InlineData(0, 5, 0)]
    [InlineData(4, 3, 2)]
    public void WeeksCovered_RoundUpToWholeWeeks(decimal days, decimal daysAWeek, int expected)
    {
        Assert.Equal(expected, IeLeave.WeeksCovered(days, daysAWeek));
    }
}
