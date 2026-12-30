using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>The minimum wage in force on a day and the check of an employee's ordinary hourly pay against it.</summary>
public class ZaMinimumWageTests
{
    private static readonly DateTime NewYearsEve = new(2026, 12, 31);

    private static ZaMinimumWageRates RatesOn(DateTime date) =>
        (ZaPayrollRateService.Shared.GetForDate(date) ?? throw new Xunit.Sdk.XunitException($"No edition for {date:yyyy-MM-dd}.")).MinimumWage;

    private static readonly ZaWageMeasure National = new();

    [Fact]
    public void TheNationalMinimumWageRoseOnTheFirstOfMarch2026()
    {
        Assert.Equal(30.23m, ZaMinimumWage.MinimumFor(National, NewYearsEve, RatesOn(NewYearsEve)));
        Assert.Equal(28.79m, ZaMinimumWage.MinimumFor(National, new DateTime(2026, 2, 28), RatesOn(new DateTime(2026, 2, 28))));
    }

    [Fact]
    public void SiphosSalaryIsAboveTheMinimum()
    {
        Employee sipho = Person(ZaSampleStaff.Company(), "Sipho Dlamini");

        decimal hourly = ZaMinimumWage.OrdinaryHourly(sipho, 5_400m, PayFrequency.Monthly);

        Assert.Equal(31.15m, Math.Round(hourly, 2));
        Assert.False(ZaMinimumWage.IsBelow(hourly, National, NewYearsEve, RatesOn(NewYearsEve)));
    }

    [Fact]
    public void R5000AMonthForFortyFiveHoursAWeekIsBelowTheMinimum()
    {
        Employee thabo = Person(ZaSampleStaff.Company(), "Thabo Nkosi");

        decimal hourly = ZaMinimumWage.OrdinaryHourly(thabo, 5_000m, PayFrequency.Monthly);

        Assert.Equal(25.64m, Math.Round(hourly, 2));
        Assert.True(ZaMinimumWage.IsBelow(hourly, National, NewYearsEve, RatesOn(NewYearsEve)));
    }

    [Fact]
    public void AnHourlyEmployeesOrdinaryHourlyPayIsTheirRate()
    {
        Employee lerato = Person(ZaSampleStaff.Company(), "Lerato Khumalo");

        Assert.Equal(32.00m, ZaMinimumWage.OrdinaryHourly(lerato, 1_280m, PayFrequency.Weekly));
    }

    [Fact]
    public void APublicWorksWorkerIsCheckedAgainstTheEpwpRate()
    {
        var publicWorks = new ZaWageMeasure { Kind = ZaWageMeasureKind.PublicWorks };

        Assert.Equal(16.62m, ZaMinimumWage.MinimumFor(publicWorks, NewYearsEve, RatesOn(NewYearsEve)));
        Assert.False(ZaMinimumWage.IsBelow(20.00m, publicWorks, NewYearsEve, RatesOn(NewYearsEve)));
    }

    [Fact]
    public void AnOwnMinimumIsTheRateTheEmployerTyped()
    {
        var own = new ZaWageMeasure { Kind = ZaWageMeasureKind.Own, OwnHourly = 33.27m };

        Assert.Equal(33.27m, ZaMinimumWage.MinimumFor(own, NewYearsEve, RatesOn(NewYearsEve)));
        Assert.True(ZaMinimumWage.IsBelow(31.15m, own, NewYearsEve, RatesOn(NewYearsEve)));
    }

    [Fact]
    public void AnOwnMinimumWithNoRateTypedFallsBackToTheNationalMinimum()
    {
        var own = new ZaWageMeasure { Kind = ZaWageMeasureKind.Own };

        Assert.Equal(30.23m, ZaMinimumWage.MinimumFor(own, NewYearsEve, RatesOn(NewYearsEve)));
    }

    private static Employee Person(CompanyData data, string name) => data.Employees.Single(e => e.Name == name);
}
