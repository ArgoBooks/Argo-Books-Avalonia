using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>PAYE for one pay by the statutory formula, the other tax methods, the final tax-period calculation and the late-tables rework.</summary>
public class ZaPayeTests
{
    private static readonly ZaPayrollRateTable Edition = ZaPayrollRateService.Shared.GetForDate(new DateTime(2026, 12, 24))
        ?? throw new Xunit.Sdk.XunitException("No edition covers 2026-12-24.");

    private static readonly ZaIncomeTaxRates Rates = Edition.IncomeTax;

    /// <summary>One pay's input; remuneration defaults to the regular pay plus every irregular amount.</summary>
    internal static ZaPayeInput Pay(
        decimal regular,
        int periods = 12,
        int age = 40,
        decimal contributions = 0m,
        int members = 0,
        decimal fees = 0m,
        IReadOnlyList<ZaIrregular>? irregular = null,
        decimal? remuneration = null,
        ZaTaxMethod method = ZaTaxMethod.Tables,
        decimal directivePercent = 0m,
        decimal directiveAmount = 0m,
        decimal extra = 0m,
        bool casualExempt = false,
        ZaFinalPeriod? final = null)
    {
        irregular ??= [];
        return new ZaPayeInput(method, periods, age, remuneration ?? regular + irregular.Sum(i => i.Amount), regular, contributions,
            irregular, members, fees, directivePercent, directiveAmount, extra, casualExempt, final);
    }

    private static ZaPayeInput Naledi(ZaFinalPeriod? final = null) =>
        Pay(78_125m, age: 44, contributions: 9_750m, members: 3, fees: 6_900m, final: final);

    [Fact]
    public void PayAtTheThresholdHasNoTax()
    {
        Assert.Equal(0.00m, ZaPaye.Calculate(Pay(8_250m), Rates).Paye);
    }

    [Fact]
    public void TwentyThousandAMonthIsTaxedLessFromSixtyFiveAndLessAgainFromSeventyFive()
    {
        Assert.Equal(1_301.25m, ZaPaye.Calculate(Pay(20_000m, age: 70), Rates).Paye);
        Assert.Equal(1_030.50m, ZaPaye.Calculate(Pay(20_000m, age: 80), Rates).Paye);
        Assert.Equal(2_115.00m, ZaPaye.Calculate(Pay(20_000m, age: 40), Rates).Paye);
    }

    [Fact]
    public void ThreeHundredThousandAMonthReachesTheTopBracket()
    {
        Assert.Equal(118_595.75m, ZaPaye.Calculate(Pay(300_000m), Rates).Paye);
    }

    [Fact]
    public void PensionFromBothSidesComesOffBeforeTax()
    {
        ZaPayeResult result = ZaPaye.Calculate(Pay(55_000m, contributions: 8_750m, members: 2), Rates);

        Assert.Equal(8_750.00m, result.RetirementDeduction);
        Assert.Equal(46_250.00m, result.Balance);
        Assert.Equal(9_725.58m, result.TaxBeforeCredits);
        Assert.Equal(8_973.58m, result.Paye);
    }

    [Fact]
    public void NaledisDecemberPaye()
    {
        ZaPayeResult result = ZaPaye.Calculate(Naledi(), Rates);

        Assert.Equal(9_750.00m, result.RetirementDeduction);
        Assert.Equal(68_375.00m, result.Balance);
        Assert.Equal(820_500.00m, result.AnnualEquivalent);
        Assert.Equal(216_028.00m, result.AnnualTax);
        Assert.Equal(18_002.33m, result.TaxBeforeCredits);
        Assert.Equal(1_006.00m, result.MedicalCredit);
        Assert.Equal(0.00m, result.AdditionalMedicalCredit);
        Assert.Equal(16_996.33m, result.Paye);
    }

    [Fact]
    public void PietersDecemberPayeUsesBothMedicalCredits()
    {
        ZaPayeResult result = ZaPaye.Calculate(Pay(29_523.75m, age: 66, contributions: 2_800m, members: 2, fees: 3_100m), Rates);

        Assert.Equal(2_800.00m, result.RetirementDeduction);
        Assert.Equal(3_015.43m, result.TaxBeforeCredits);
        Assert.Equal(752.00m, result.MedicalCredit);
        Assert.Equal(281.05m, result.AdditionalMedicalCredit);
        Assert.Equal(752.00m, result.MedicalCreditUsed);
        Assert.Equal(281.05m, result.AdditionalMedicalCreditUsed);
        Assert.Equal(1_982.38m, result.Paye);
    }

    [Fact]
    public void AyeshasThirteenthChequeIsTaxedByTheBonusMethod()
    {
        ZaPayeResult result = ZaPaye.Calculate(Pay(22_500m, age: 31, irregular: [new ZaIrregular(ZaIrregularKind.Annual, 22_000m, 0)]), Rates);

        Assert.Equal(2_731.00m, result.PeriodTax);
        Assert.Equal(5_720.00m, result.IrregularTax);
        Assert.Equal(8_451.00m, result.TaxBeforeCredits);
        Assert.Equal(8_451.00m, result.Paye);
    }

    [Fact]
    public void ACasualWorkerPaysAQuarterOfTheBalance()
    {
        Assert.Equal(500.00m, ZaPaye.Calculate(Pay(2_000m, method: ZaTaxMethod.Casual), Rates).Paye);
    }

    [Fact]
    public void ACasualWorkerOnAFullDayUnderTheDailyLimitPaysNothing()
    {
        Assert.Equal(0.00m, ZaPaye.Calculate(Pay(2_000m, method: ZaTaxMethod.Casual, casualExempt: true), Rates).Paye);
    }

    [Fact]
    public void APercentageDirectiveReplacesTheWholeCalculationMedicalCreditIncluded()
    {
        ZaPayeResult result = ZaPaye.Calculate(Pay(30_000m, members: 2, method: ZaTaxMethod.DirectivePercent, directivePercent: 18m), Rates);

        Assert.Equal(0.00m, result.MedicalCredit);
        Assert.Equal(5_400.00m, result.Paye);
    }

    [Fact]
    public void AnAmountDirectiveTakesItsAmount()
    {
        Assert.Equal(1_200.00m, ZaPaye.Calculate(Pay(30_000m, method: ZaTaxMethod.DirectiveAmount, directiveAmount: 1_200m), Rates).Paye);
    }

    [Fact]
    public void ANonResidentDirectorPaysAQuarterOfTheFees()
    {
        Assert.Equal(10_000.00m, ZaPaye.Calculate(Pay(40_000m, method: ZaTaxMethod.NonResidentDirector), Rates).Paye);
    }

    [Fact]
    public void ExtraTaxTheEmployeeAskedForIsAddedOnTop()
    {
        Assert.Equal(2_215.00m, ZaPaye.Calculate(Pay(20_000m, extra: 100m), Rates).Paye);
    }

    [Fact]
    public void AyeshasTaxPeriodToHerLastDay()
    {
        ZaFinalPeriod final = new(247_500m, [22_000m, 6_600m], 11, 0m, 33_030m);

        Assert.Equal(37_477.00m, ZaPaye.TaxForPeriod(final, 12, 31, Rates));
    }

    [Fact]
    public void AyeshasFinalPayTakesTheTaxPeriodLessWhatWasTaken()
    {
        ZaFinalPeriod final = new(247_500m, [22_000m, 6_600m], 11, 0m, 33_030m);

        ZaPayeResult result = ZaPaye.Calculate(Pay(22_500m, age: 31, irregular: [new ZaIrregular(ZaIrregularKind.Annual, 6_600m, 0)], final: final), Rates);

        Assert.Equal(4_447.00m, result.Paye);
        Assert.Equal(0.00m, result.Adjustment);
    }

    [Fact]
    public void NaledisFebruaryPayEvensUpTheYear()
    {
        ZaFinalPeriod final = new(12 * 68_375m, [], 12, 12_072.00m, 186_959.63m);

        ZaPayeResult result = ZaPaye.Calculate(Naledi(final), Rates);

        Assert.Equal(16_996.37m, result.Paye);
        Assert.Equal(0.04m, result.Adjustment);
    }

    /// <summary>A March line worked on the carried-forward tables, with medical credits that bring its PAYE to 2,000.00.</summary>
    private static ZaTaxWorking MarchLine() => new()
    {
        Method = ZaTaxMethod.Tables,
        PeriodsInYear = 12,
        Remuneration = 26_600m,
        Balance = 26_600m,
        AnnualEquivalent = 319_200m,
        AnnualTax = 45_564m,
        PeriodTax = 3_797.00m,
        TaxBeforeCredits = 3_797.00m,
        MedicalCredit = 1_797.00m,
        MedicalCreditUsed = 1_797.00m,
        Paye = 2_000.00m,
        EditionCarriedForward = true,
    };

    [Fact]
    public void ABiggerRebateInTheNewTablesShowsAnOverDeduction()
    {
        ZaPayrollRateTable copy = ZaRateFile.Copy(Edition);
        copy.IncomeTax.Rebates.Primary = 18_000m;

        Assert.Equal(-15.00m, ZaPaye.Rework([MarchLine()], 40, copy.IncomeTax));
    }

    [Fact]
    public void ReworkingWithTheSameTablesChangesNothing()
    {
        Assert.Equal(0.00m, ZaPaye.Rework([MarchLine()], 40, Rates));
    }

    [Fact]
    public void AVoidedLineAndItsReversalCancelSoOnlyTheReplacementIsReworked()
    {
        ZaPayrollRateTable copy = ZaRateFile.Copy(Edition);
        copy.IncomeTax.Rebates.Primary = 18_000m;
        ZaTaxWorking march = MarchLine();
        ZaTaxWorking reversal = march with
        {
            Remuneration = -march.Remuneration,
            Balance = -march.Balance,
            AnnualEquivalent = -march.AnnualEquivalent,
            AnnualTax = -march.AnnualTax,
            PeriodTax = -march.PeriodTax,
            TaxBeforeCredits = -march.TaxBeforeCredits,
            MedicalCredit = -march.MedicalCredit,
            MedicalCreditUsed = -march.MedicalCreditUsed,
            Paye = -march.Paye,
        };

        Assert.Equal(0.00m, ZaPaye.Rework([march, reversal], 40, copy.IncomeTax));
        Assert.Equal(-15.00m, ZaPaye.Rework([march, reversal, MarchLine()], 40, copy.IncomeTax));
    }
}
