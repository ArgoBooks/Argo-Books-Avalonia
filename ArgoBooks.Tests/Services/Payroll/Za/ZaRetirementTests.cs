using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>Retirement fund contributions that come off pay before tax: the contributions, 27.5% of remuneration and the yearly cap shared over the pays.</summary>
public class ZaRetirementTests
{
    private static readonly ZaIncomeTaxRates Rates = ZaIncomeTaxTests.RatesOn(new DateTime(2026, 12, 24));

    [Fact]
    public void TheYearlyCapSharedOverTwelveMonthsLimitsALargeContribution()
    {
        Assert.Equal(35_833.33m, ZaRetirement.Deduction(60_000m, 200_000m, 12, Rates));
    }

    [Fact]
    public void NaledisContributionsComeOffInFull()
    {
        Assert.Equal(9_750.00m, ZaRetirement.Deduction(9_750m, 78_125m, 12, Rates));
    }

    [Fact]
    public void TwentySevenAndAHalfPercentOfRemunerationLimitsTheDeduction()
    {
        Assert.Equal(2_750.00m, ZaRetirement.Deduction(5_000m, 10_000m, 12, Rates));
    }
}
