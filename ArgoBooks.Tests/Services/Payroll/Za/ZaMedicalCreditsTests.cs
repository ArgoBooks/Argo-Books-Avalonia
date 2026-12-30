using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>The medical scheme fees tax credit and the additional credit for 65 and older, per pay.</summary>
public class ZaMedicalCreditsTests
{
    private static readonly ZaIncomeTaxRates Rates = ZaIncomeTaxTests.RatesOn(new DateTime(2026, 12, 24));

    [Fact]
    public void ThreePeopleAMonthIsNaledisCredit()
    {
        Assert.Equal(1_006.00m, ZaMedicalCredits.PeriodCredit(3, 12, Rates));
    }

    [Fact]
    public void WeeklyAndFortnightlyCreditsAreTheMonthlyCreditTimesTwelveOverThePays()
    {
        Assert.Equal(173.54m, ZaMedicalCredits.PeriodCredit(2, 52, Rates));
        Assert.Equal(347.08m, ZaMedicalCredits.PeriodCredit(2, 26, Rates));
    }

    [Fact]
    public void MonthlyCreditCountsTheMainMemberTheFirstDependantAndTheRest()
    {
        Assert.Equal(0m, ZaMedicalCredits.MonthlyCredit(0, Rates));
        Assert.Equal(376m, ZaMedicalCredits.MonthlyCredit(1, Rates));
        Assert.Equal(752m, ZaMedicalCredits.MonthlyCredit(2, Rates));
        Assert.Equal(1_260m, ZaMedicalCredits.MonthlyCredit(4, Rates));
    }

    [Fact]
    public void PietersAdditionalCreditIsAThirdOfTheFeesAboveThreeTimesHisCredit()
    {
        Assert.Equal(281.05m, ZaMedicalCredits.PeriodAdditionalCredit(66, 2, 3_100m, 12, Rates));
    }

    [Fact]
    public void NoAdditionalCreditUnderSixtyFive()
    {
        Assert.Equal(0.00m, ZaMedicalCredits.PeriodAdditionalCredit(64, 2, 3_100m, 12, Rates));
        Assert.Equal(0.00m, ZaMedicalCredits.PeriodAdditionalCredit(-1, 2, 3_100m, 12, Rates));
    }

    [Fact]
    public void TheCreditNeverTakesTaxBelowZero()
    {
        ZaPayeResult result = ZaPaye.Calculate(ZaPayeTests.Pay(8_250m, members: 2), Rates);

        Assert.Equal(752.00m, result.MedicalCredit);
        Assert.Equal(0.00m, result.MedicalCreditUsed);
        Assert.Equal(0.00m, result.Paye);
    }

    [Fact]
    public void TheAdditionalCreditIsUsedOnlyAfterTheMainCredit()
    {
        ZaPayeResult result = ZaPaye.Calculate(ZaPayeTests.Pay(17_500m, age: 66, members: 2, fees: 4_000m), Rates);

        Assert.Equal(851.25m, result.TaxBeforeCredits);
        Assert.Equal(752.00m, result.MedicalCreditUsed);
        Assert.Equal(580.75m, result.AdditionalMedicalCredit);
        Assert.Equal(99.25m, result.AdditionalMedicalCreditUsed);
        Assert.Equal(0.00m, result.Paye);
    }
}
