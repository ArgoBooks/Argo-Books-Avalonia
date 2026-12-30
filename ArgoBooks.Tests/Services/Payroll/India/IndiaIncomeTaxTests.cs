using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.Payroll.India;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.India;

/// <summary>Tax on a total income for 2026-27, against the department's slabs, rebate, surcharge and cess.</summary>
public class IndiaIncomeTaxTests
{
    private static readonly IndiaIncomeTaxRates Rates = IndiaTaxTestData.IncomeTax();

    private static IndiaTaxOnIncome New(decimal income) => IndiaIncomeTax.TaxOn(income, IndiaTaxRegime.New, 32, Rates);

    private static IndiaTaxOnIncome Old(decimal income, int age = 32) => IndiaIncomeTax.TaxOn(income, IndiaTaxRegime.Old, age, Rates);

    [Fact]
    public void PriyasNewRegimeYearIsTheDesignsFigures()
    {
        IndiaTaxOnIncome tax = New(14_25_000m);

        Assert.Equal(93_750m, tax.Tax);
        Assert.Equal(0m, tax.Rebate);
        Assert.Equal(3_750m, tax.Cess);
        Assert.Equal(97_500m, tax.Payable);
    }

    [Fact]
    public void PriyasOldRegimeYearIsTheDesignsFigure()
    {
        IndiaTaxOnIncome tax = Old(13_36_500m);

        Assert.Equal(2_13_450m, tax.Tax);
        Assert.Equal(8_538m, tax.Cess);
        Assert.Equal(2_21_990m, tax.Payable);
    }

    [Fact]
    public void NoTaxUpToTwelveLakhUnderTheNewRegime()
    {
        IndiaTaxOnIncome tax = New(12_00_000m);

        Assert.Equal(60_000m, tax.Tax);
        Assert.Equal(60_000m, tax.Rebate);
        Assert.Equal(0m, tax.Payable);
    }

    [Fact]
    public void JustOverTwelveLakhTheTaxIsNoMoreThanTheIncomeAboveIt()
    {
        IndiaTaxOnIncome tax = New(12_10_000m);

        Assert.Equal(61_500m, tax.Tax);
        Assert.Equal(51_500m, tax.Rebate);
        Assert.Equal(10_400m, tax.Payable);
    }

    [Fact]
    public void MarginalReliefEndsWhereTheTaxIsLessThanTheIncomeAboveTwelveLakh()
    {
        IndiaTaxOnIncome tax = New(12_80_000m);

        Assert.Equal(72_000m, tax.Tax);
        Assert.Equal(0m, tax.Rebate);
        Assert.Equal(74_880m, tax.Payable);
    }

    [Fact]
    public void OldRegimeRebateStopsAtFiveLakhWithNoMarginalRelief()
    {
        Assert.Equal(0m, Old(5_00_000m).Payable);

        IndiaTaxOnIncome over = Old(5_00_010m);
        Assert.Equal(0m, over.Rebate);
        Assert.Equal(13_000m, over.Payable);
    }

    [Theory]
    [InlineData(59, 1_12_500)]
    [InlineData(60, 1_10_000)]
    [InlineData(80, 1_00_000)]
    public void OldRegimeSlabsAreLowerForSeniorResidents(int age, int tax)
    {
        Assert.Equal((decimal)tax, Old(10_00_000m, age).Tax);
    }

    [Fact]
    public void SurchargeIsCappedAtTheIncomeAboveFiftyLakh()
    {
        IndiaTaxOnIncome tax = New(50_10_000m);

        Assert.Equal(10_83_000m, tax.Tax);
        Assert.Equal(7_000m, tax.Surcharge);
        Assert.Equal(11_33_600m, tax.Payable);
    }

    [Fact]
    public void SurchargeIsTenPercentWellAboveFiftyLakh()
    {
        IndiaTaxOnIncome tax = New(60_00_000m);

        Assert.Equal(13_80_000m, tax.Tax);
        Assert.Equal(1_38_000m, tax.Surcharge);
        Assert.Equal(15_78_720m, tax.Payable);
    }

    [Fact]
    public void TheOldRegimeHasAHigherSurchargeAboveFiveCrore()
    {
        IndiaTaxOnIncome tax = Old(6_00_00_000m);

        Assert.Equal(tax.Tax * 0.37m, tax.Surcharge);
    }

    [Theory]
    [InlineData(2_21_988, 2_21_990)]
    [InlineData(104.99, 100)]
    [InlineData(105, 110)]
    [InlineData(97_500, 97_500)]
    [InlineData(0, 0)]
    public void AmountsRoundToTheNearestTenRupeesAfterDroppingPaise(double amount, double rounded)
    {
        Assert.Equal((decimal)rounded, IndiaIncomeTax.RoundToTen((decimal)amount));
    }

    [Fact]
    public void TotalIncomeIsRoundedBeforeTheTax()
    {
        Assert.Equal(14_25_000m, New(14_24_996m).TotalIncome);
    }

    [Theory]
    [InlineData(1967, 4, 1, 60)]
    [InlineData(1967, 4, 2, 59)]
    [InlineData(1946, 6, 30, 80)]
    public void AgeIsCountedAtTheEndOfTheTaxYear(int year, int month, int day, int age)
    {
        Assert.Equal(age, IndiaIncomeTax.AgeAtEndOf(new DateTime(2027, 3, 31), new DateTime(year, month, day)));
    }

    [Fact]
    public void NoDateOfBirthCountsAsUnderSixty()
    {
        Assert.Equal(0, IndiaIncomeTax.AgeAtEndOf(new DateTime(2027, 3, 31), null));
    }
}
