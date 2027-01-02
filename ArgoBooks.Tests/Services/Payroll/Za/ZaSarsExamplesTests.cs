using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Za.ZaPayeTests;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>SARS's worked examples for 2027: the formula's figure to the cent, and SARS's printed figure, read from banded tables, within the stated gap.</summary>
public class ZaSarsExamplesTests
{
    private static readonly ZaIncomeTaxRates Rates = ZaIncomeTaxTests.RatesOn(new DateTime(2026, 12, 24));

    private static void Matches(decimal expected, decimal sars, decimal tolerance, decimal actual)
    {
        Assert.Equal(expected, actual);
        Assert.True(Math.Abs(actual - sars) <= tolerance, $"{actual} is more than R{tolerance} from SARS's {sars}.");
    }

    private static ZaIrregular Spread(decimal amount, int covers) => new(ZaIrregularKind.Spread, amount, covers);

    [Fact]
    public void Example1MonthlyWithPensionRetirementAnnuityAndMedicalAid()
    {
        ZaPayeResult result = ZaPaye.Calculate(Pay(18_600m, contributions: 1_100m, members: 2), Rates);

        Matches(913.00m, 908m, 5m, result.Paye);
    }

    [Fact]
    public void Example2Fortnightly()
    {
        ZaPayeResult result = ZaPaye.Calculate(Pay(8_980m, periods: 26, contributions: 480m, members: 2), Rates);

        Matches(844.62m, 844m, 1m, result.TaxBeforeCredits);
        Matches(497.54m, 468m, 30m, result.Paye);
    }

    [Fact]
    public void Example3Weekly()
    {
        ZaPayeResult result = ZaPaye.Calculate(Pay(3_600m, periods: 52, contributions: 160m, members: 2), Rates);

        Matches(276.51m, 276m, 1m, result.TaxBeforeCredits);
        Matches(102.97m, 88m, 15m, result.Paye);
    }

    [Fact]
    public void Example4Annual()
    {
        decimal formula = ZaIncomeTax.AnnualTax(182_400m, 40, Rates) - 2 * 376m * 12;

        Matches(5_988.00m, 5_960m, 30m, formula);
        Assert.Equal(formula, ZaPaye.Calculate(Pay(186_000m, periods: 1, contributions: 3_600m, members: 2), Rates).Paye);
    }

    [Fact]
    public void Example5Bonus()
    {
        ZaPayeResult result = ZaPaye.Calculate(Pay(28_000m, irregular: [new ZaIrregular(ZaIrregularKind.Annual, 14_800m, 0)]), Rates);

        Matches(8_009.00m, 7_949m, 60m, result.Paye);
    }

    [Fact]
    public void Example6SevenMonthTaxPeriod()
    {
        ZaFinalPeriod final = new(110_000m, [], 7, 0m, 0m);

        ZaPayeResult result = ZaPaye.Calculate(Pay(0m, final: final), Rates);

        Matches(9_405.00m, 9_424.33m, 20m, ZaPaye.TaxForPeriod(final, 12, 40, Rates));
        Assert.Equal(188_571.43m, result.AnnualEquivalent);
        Assert.Equal(16_122.86m, result.AnnualTax);
        Assert.Equal(9_405.00m, result.Paye);
    }

    [Fact]
    public void Example7QuarterlyCommission()
    {
        ZaPayeResult result = ZaPaye.Calculate(Pay(17_185m, irregular: [Spread(13_500m, 3)]), Rates);

        Matches(4_340.70m, 4_356m, 20m, result.Paye);
    }

    [Fact]
    public void Example8BackDatedIncrease()
    {
        ZaPayeResult result = ZaPaye.Calculate(Pay(28_300m, irregular: [Spread(1_500m, 5)]), Rates);

        Matches(4_629.00m, 4_645m, 20m, result.Paye);
    }

    [Fact]
    public void Example9AdvanceSalary()
    {
        ZaPayeResult result = ZaPaye.Calculate(Pay(0m, irregular: [Spread(84_000m, 3)]), Rates);

        Matches(12_483.00m, 12_513m, 30m, result.Paye);
    }

    [Fact]
    public void Example10Overtime()
    {
        ZaPayeResult result = ZaPaye.Calculate(Pay(16_900m), Rates);

        Matches(1_557.00m, 1_551m, 10m, result.Paye);
    }

    [Fact]
    public void Example11WeeklyBonusEarnedOverFourWeeks()
    {
        ZaPayeResult result = ZaPaye.Calculate(Pay(13_287m, periods: 52, irregular: [Spread(1_200m, 4)]), Rates);

        Matches(3_642.13m, 3_613m, 30m, result.Paye);
    }

    [Fact]
    public void Example12WeeklyJoinerPaidForThreeOfSevenDays()
    {
        decimal portion = ZaBcea.Portion(new DateTime(2027, 1, 4), new DateTime(2027, 1, 10), new DateTime(2027, 1, 8), null);
        ZaPayeResult result = ZaPaye.Calculate(Pay(1_090m, periods: 52) with { PeriodPortion = portion }, Rates);

        Assert.Equal(0.4285m, portion);
        Assert.Equal(132_275.38m, result.AnnualEquivalent);
        Assert.Equal(5_989.57m, result.AnnualTax);
        Matches(49.36m, 49m, 1m, result.Paye);
    }

    [Fact]
    public void Example13FortnightlyJoinerPaidForEightOfFourteenDays()
    {
        ZaPayeResult result = ZaPaye.Calculate(Pay(3_244m, periods: 26) with { PeriodPortion = 0.5714m }, Rates);

        Assert.Equal(147_609.38m, result.AnnualEquivalent);
        Assert.Equal(8_749.69m, result.AnnualTax);
        Matches(192.29m, 193m, 1m, result.Paye);
    }

    [Fact]
    public void Example14MonthlyJoinerPaidForFifteenOfThirtyDays()
    {
        ZaPayeResult result = ZaPaye.Calculate(Pay(6_500m) with { PeriodPortion = 0.5m }, Rates);

        Assert.Equal(156_000.00m, result.AnnualEquivalent);
        Assert.Equal(10_260.00m, result.AnnualTax);
        Matches(427.50m, 429m, 2m, result.Paye);
    }
}
