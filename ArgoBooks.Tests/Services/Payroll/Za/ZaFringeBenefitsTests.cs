using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>The staff loan benefit at the official rate of interest and the company car benefit.</summary>
public class ZaFringeBenefitsTests
{
    private static ZaFringeBenefitRates RatesOn(DateTime date) =>
        (ZaPayrollRateService.Shared.GetForDate(date) ?? throw new Xunit.Sdk.XunitException($"No edition for {date:yyyy-MM-dd}.")).FringeBenefits;

    private static ZaFringeBenefitRates Rates => RatesOn(new DateTime(2026, 12, 24));

    [Fact]
    public void TheOfficialRateFollowsTheRepoRateThroughTheYear()
    {
        Assert.Equal(0.0775m, ZaFringeBenefits.OfficialRate(new DateTime(2026, 3, 31), Rates));
        Assert.Equal(0.08m, ZaFringeBenefits.OfficialRate(new DateTime(2026, 7, 31), Rates));
        Assert.Equal(0.0825m, ZaFringeBenefits.OfficialRate(new DateTime(2026, 12, 31), Rates));
    }

    [Fact]
    public void AnInterestFreeLoanIsTaxedAtTheOfficialRateOnThePeriodsLastDay()
    {
        Assert.Equal(123.75m, ZaFringeBenefits.LoanBenefit(18_000m, 0m, new DateTime(2026, 12, 31), 12, Rates));
        Assert.Equal(174.38m, ZaFringeBenefits.LoanBenefit(27_000m, 0m, new DateTime(2026, 3, 31), 12, Rates));
    }

    [Fact]
    public void ACasualLoanOfR3000OrLessCarriesNoBenefit()
    {
        Assert.Equal(0.00m, ZaFringeBenefits.LoanBenefit(3_000m, 0m, new DateTime(2026, 12, 31), 12, Rates));
    }

    [Fact]
    public void InterestTheEmployeePaysComesOffTheBenefit()
    {
        Assert.Equal(48.75m, ZaFringeBenefits.LoanBenefit(18_000m, 0.05m, new DateTime(2026, 12, 31), 12, Rates));
    }

    [Fact]
    public void InterestAboveTheOfficialRateCarriesNoBenefit()
    {
        Assert.Equal(0.00m, ZaFringeBenefits.LoanBenefit(18_000m, 0.10m, new DateTime(2026, 12, 31), 12, Rates));
    }

    [Fact]
    public void PietersLoanBenefitForMarchToDecemberIsR1495And64()
    {
        decimal total = 0m;
        for (int month = 0; month < 10; month++)
        {
            DateTime periodEnd = new DateTime(2026, 3 + month, 1).AddMonths(1).AddDays(-1);
            total += ZaFringeBenefits.LoanBenefit(27_000m - 1_000m * month, 0m, periodEnd, 12, RatesOn(periodEnd));
        }

        Assert.Equal(1_495.64m, total);
    }

    [Fact]
    public void ACompanyCarIsTaxedOnThreeAndAHalfPercentOfItsValueAMonth()
    {
        Assert.Equal(new ZaCarBenefit(14_000.00m, 11_200.00m), ZaFringeBenefits.CompanyCar(new ZaCompanyCar { DeterminedValue = 400_000m }, 12, Rates));
    }

    [Fact]
    public void AMaintenancePlanLowersTheCarRate()
    {
        Assert.Equal(new ZaCarBenefit(13_000.00m, 10_400.00m),
            ZaFringeBenefits.CompanyCar(new ZaCompanyCar { DeterminedValue = 400_000m, MaintenancePlan = true }, 12, Rates));
    }

    [Fact]
    public void ACarMostlyForBusinessHasTwentyPercentTaxed()
    {
        Assert.Equal(new ZaCarBenefit(14_000.00m, 2_800.00m),
            ZaFringeBenefits.CompanyCar(new ZaCompanyCar { DeterminedValue = 400_000m, MostlyBusiness = true }, 12, Rates));
    }

    [Fact]
    public void WhatTheEmployeePaysForTheCarComesOffBeforeTheTaxedShare()
    {
        ZaCarBenefit benefit = ZaFringeBenefits.CompanyCar(new ZaCompanyCar { DeterminedValue = 400_000m, EmployeePaysMonthly = 1_000m }, 12, Rates);

        Assert.Equal(10_400.00m, benefit.Taxable);
    }

    [Fact]
    public void AWeeklyCarBenefitIsTheMonthlyValueTimesTwelveOverFiftyTwo()
    {
        Assert.Equal(3_230.77m, ZaFringeBenefits.CompanyCar(new ZaCompanyCar { DeterminedValue = 400_000m }, 52, Rates).Value);
    }
}
