using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>The taxed share of a travel allowance and how kilometre pay splits between SARS's rate and the taxed rest.</summary>
public class ZaAllowancesTests
{
    private static ZaAllowanceRates Rates =>
        (ZaPayrollRateService.Shared.GetForDate(new DateTime(2026, 12, 24)) ?? throw new Xunit.Sdk.XunitException("No edition for 2026-12-24.")).Allowances;

    [Fact]
    public void EightyPercentOfATravelAllowanceIsTaxed()
    {
        Assert.Equal(4_800.00m, ZaAllowances.TravelTaxable(6_000m, false, Rates));
    }

    [Fact]
    public void TwentyPercentIsTaxedWhenTheCarIsMostlyForBusiness()
    {
        Assert.Equal(1_200.00m, ZaAllowances.TravelTaxable(6_000m, true, Rates));
    }

    [Fact]
    public void KilometrePayAboveTheRateIsTaxedAndTheRestGoesUnder3702()
    {
        Assert.Equal(new ZaKilometreSplit(4_950.00m, "3702", 550.00m), ZaAllowances.Kilometres(1_000m, 5_500m, false, Rates));
    }

    [Fact]
    public void KilometrePayWithATravelAllowanceGoesUnder3702()
    {
        Assert.Equal(new ZaKilometreSplit(4_950.00m, "3702", 550.00m), ZaAllowances.Kilometres(1_000m, 5_500m, true, Rates));
        Assert.Equal(new ZaKilometreSplit(4_000.00m, "3702", 0.00m), ZaAllowances.Kilometres(1_000m, 4_000m, true, Rates));
    }

    [Fact]
    public void KilometrePayWithinTheRateAloneGoesUnder3703()
    {
        Assert.Equal(new ZaKilometreSplit(4_000.00m, "3703", 0.00m), ZaAllowances.Kilometres(1_000m, 4_000m, false, Rates));
    }
}
