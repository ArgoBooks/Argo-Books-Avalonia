using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>Hourly and daily rates, overtime, Sunday and public holiday pay, and part periods, as the Basic Conditions of Employment Act works them out.</summary>
public class ZaBceaTests
{
    private static ZaBceaRates Rates =>
        (ZaPayrollRateService.Shared.GetForDate(new DateTime(2026, 12, 24)) ?? throw new Xunit.Sdk.XunitException("No edition for 2026-12-24.")).Bcea;

    [Fact]
    public void ThabosHourlyRateIsHisMonthlyPayOverFourAndAThirdWeeks()
    {
        Assert.Equal(36.923077m, Math.Round(ZaBcea.HourlyRate(7_200m, 45m), 6));
    }

    [Fact]
    public void ThabosSixOvertimeHoursArePaidAtTimeAndAHalf()
    {
        Assert.Equal(332.31m, ZaBcea.Overtime(ZaBcea.HourlyRate(7_200m, 45m), 6m, Rates));
    }

    [Fact]
    public void LeratosSundayHoursAreDoubleUnlessSheUsuallyWorksSundays()
    {
        Assert.Equal(320.00m, ZaBcea.Sunday(32m, 5m, false, Rates));
        Assert.Equal(240.00m, ZaBcea.Sunday(32m, 5m, true, Rates));
    }

    [Fact]
    public void PublicHolidayWorkIsDouble()
    {
        Assert.Equal(512.00m, ZaBcea.PublicHoliday(32m, 8m, Rates));
    }

    [Fact]
    public void WeeklyHourlyRateIsTheWeeksPayOverItsHours()
    {
        Assert.Equal(32m, ZaBcea.HourlyRateWeekly(1_280m, 40m));
    }

    [Fact]
    public void MonthlyDayRateIsSalaryOverTheWorkingDaysInAnAverageMonth()
    {
        Assert.Equal(1_015.38m, Math.Round(ZaBcea.DayRate(22_000m, PayFrequency.Monthly, 5m), 2));
    }

    [Fact]
    public void WeeklyAndFortnightlyDayRatesAreTheSameDay()
    {
        Assert.Equal(256m, ZaBcea.DayRate(1_280m, PayFrequency.Weekly, 5m));
        Assert.Equal(256m, ZaBcea.DayRate(2_560m, PayFrequency.Biweekly, 5m));
    }

    [Fact]
    public void TwiceMonthlyPayHasNoDayRate()
    {
        Assert.Throws<ZaPayrollNotSupportedException>(() => ZaBcea.DayRate(10_000m, PayFrequency.SemiMonthly, 5m));
    }

    [Fact]
    public void MonthlyHoursAreTheWeeksHoursTimesFiftyTwoOverTwelve()
    {
        Assert.Equal(173.33m, Math.Round(ZaBcea.MonthlyHours(40m), 2));
        Assert.Equal(195m, ZaBcea.MonthlyHours(45m));
    }

    [Fact]
    public void LeavingMidMonthPaysTheCalendarDaysEmployed()
    {
        Assert.Equal(10_645.16m, ZaBcea.ProRata(22_000m, new DateTime(2027, 1, 1), new DateTime(2027, 1, 31), null, new DateTime(2027, 1, 15)));
    }

    [Fact]
    public void AWholePeriodPaysTheWholeSalary()
    {
        Assert.Equal(22_000m, ZaBcea.ProRata(22_000m, new DateTime(2027, 1, 1), new DateTime(2027, 1, 31), new DateTime(2023, 5, 2), null));
    }

    [Fact]
    public void APeriodOutsideEmploymentPaysNothing()
    {
        Assert.Equal(0m, ZaBcea.ProRata(22_000m, new DateTime(2027, 2, 1), new DateTime(2027, 2, 28), null, new DateTime(2027, 1, 29)));
    }
}
