using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>The year's income tax by SARS's brackets less the rebates for the age at the end of the tax year.</summary>
public class ZaIncomeTaxTests
{
    private static readonly ZaIncomeTaxRates Rates = RatesOn(new DateTime(2026, 12, 24));

    internal static ZaIncomeTaxRates RatesOn(DateTime date) =>
        (ZaPayrollRateService.Shared.GetForDate(date) ?? throw new Xunit.Sdk.XunitException($"No edition covers {date:yyyy-MM-dd}.")).IncomeTax;

    [Fact]
    public void TwoHundredAndTenThousandAtFortyIsInTheFirstBracket()
    {
        Assert.Equal(19_980.00m, ZaIncomeTax.AnnualTax(210_000m, 40, Rates));
    }

    [Fact]
    public void NaledisYearIsInTheFifthBracket()
    {
        Assert.Equal(216_028.00m, ZaIncomeTax.AnnualTax(820_500m, 44, Rates));
    }

    [Fact]
    public void PietersYearHasTheSecondaryRebate()
    {
        Assert.Equal(36_185.10m, ZaIncomeTax.AnnualTax(320_685m, 66, Rates));
    }

    [Fact]
    public void TheThresholdPaysNoTax()
    {
        Assert.Equal(0.00m, ZaIncomeTax.AnnualTax(99_000m, 40, Rates));
    }

    [Fact]
    public void The2026ThresholdPaysNoTaxUnderThe2026Edition()
    {
        ZaIncomeTaxRates rates2026 = RatesOn(new DateTime(2025, 6, 30));

        Assert.Equal(0.00m, ZaIncomeTax.AnnualTax(95_750m, 40, rates2026));
    }

    [Fact]
    public void TheAnnualTablesExampleIncomeIsTaxedByTheFormula()
    {
        Assert.Equal(15_012.00m, ZaIncomeTax.AnnualTax(182_400m, 40, Rates));
    }

    [Fact]
    public void RebatesGrowAtSixtyFiveAndSeventyFiveAndAnUnknownAgeCountsAsUnderSixtyFive()
    {
        Assert.Equal(17_820m, ZaIncomeTax.Rebates(-1, Rates));
        Assert.Equal(17_820m + 9_765m, ZaIncomeTax.Rebates(65, Rates));
        Assert.Equal(17_820m + 9_765m + 3_249m, ZaIncomeTax.Rebates(75, Rates));
    }

    [Fact]
    public void TaxIsNeverBelowZero()
    {
        Assert.Equal(0m, ZaIncomeTax.AnnualTax(50_000m, 40, Rates));
        Assert.Equal(0m, ZaIncomeTax.BracketTax(0m, Rates));
    }
}
