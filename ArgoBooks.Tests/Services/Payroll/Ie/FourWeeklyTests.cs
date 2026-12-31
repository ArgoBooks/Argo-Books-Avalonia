using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Za;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>Four-weekly pay has 13 periods and Revenue's name, and the Canadian, US and South African code that has no four-weekly rules refuses it rather than guessing.</summary>
public class FourWeeklyTests
{
    [Fact]
    public void FourWeekly_HasThirteenPeriodsAndItsName()
    {
        Assert.Equal(13, PayFrequency.FourWeekly.PeriodsPerYear());
        Assert.Equal("Four-weekly", PayFrequency.FourWeekly.DisplayName());
        Assert.Equal(4, (int)PayFrequency.FourWeekly);
    }

    [Fact]
    public void IrelandsFrequencies_AreTheFourWithRevenuesNames()
    {
        Assert.Equal([PayFrequency.Weekly, PayFrequency.Biweekly, PayFrequency.FourWeekly, PayFrequency.Monthly], IeFrequencies.All);
        Assert.Equal(["WEEKLY", "FORTNIGHTLY", "FOUR_WEEKLY", "MONTHLY"], IeFrequencies.All.Select(IeFrequencies.RevenueName));
        Assert.Equal(["Weekly", "Fortnightly", "Four-weekly", "Monthly"], IeFrequencies.All.Select(IeFrequencies.DisplayName));
        Assert.False(IeFrequencies.IsIrish(PayFrequency.SemiMonthly));
        Assert.Throws<NotSupportedException>(() => IeFrequencies.RevenueName(PayFrequency.SemiMonthly));
    }

    [Fact]
    public void TheRecordOfEmployment_RefusesFourWeeklyPay()
    {
        Assert.Throws<NotSupportedException>(() => RoeCodes.PayPeriodType(PayFrequency.FourWeekly));
        Assert.Throws<NotSupportedException>(() => RoeService.HoursPeriodCount(PayFrequency.FourWeekly));
        Assert.Throws<NotSupportedException>(() => RoeService.EarningsPeriodCount(PayFrequency.FourWeekly));
    }

    [Fact]
    public void SouthAfricanTables_RefuseFourWeeklyPay()
    {
        Assert.Throws<ZaPayrollNotSupportedException>(() => ZaTaxYear.PeriodsInYear(PayFrequency.FourWeekly));
    }

    [Fact]
    public void TheOtherFrequencies_KeepTheirFigures()
    {
        Assert.Equal([52, 26, 24, 12], new[] { PayFrequency.Weekly, PayFrequency.Biweekly, PayFrequency.SemiMonthly, PayFrequency.Monthly }.Select(f => f.PeriodsPerYear()));
        Assert.Equal("B", RoeCodes.PayPeriodType(PayFrequency.Biweekly));
    }
}
