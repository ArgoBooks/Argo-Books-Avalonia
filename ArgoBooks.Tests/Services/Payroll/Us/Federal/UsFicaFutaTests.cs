using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Federal;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.Federal;

// Figures: Pub. 15 (2026) sections 5 and 14 and the DOL final 2026 FUTA credit reduction list (California 1.5%).
public class UsFicaFutaTests
{
    private static UsFederalRates Rates2026 => UsTestEditions.Load("2026-07").Federal;

    private static UsFederalRates Rates2027 => UsTestEditions.Load("2027-01").Federal;

    [Fact]
    public void SocialSecurity_ChargesBothSidesBelowTheWageBase()
    {
        // 3,000 x 6.2% = 186.00 each.
        var tax = UsFicaFuta.SocialSecurity(Rates2026, 3000m, 0m);

        Assert.Equal(186m, tax.Employee);
        Assert.Equal(186m, tax.Employer);
        Assert.Equal(3000m, tax.TaxableWages);
    }

    [Fact]
    public void SocialSecurity_StopsExactlyAtTheWageBase()
    {
        // 183,000 paid so far; 184,500 - 183,000 = 1,500 of the 5,000 is taxable. 1,500 x 6.2% = 93.00 each.
        var tax = UsFicaFuta.SocialSecurity(Rates2026, 5000m, 183000m);

        Assert.Equal(1500m, tax.TaxableWages);
        Assert.Equal(93m, tax.Employee);
        Assert.Equal(93m, tax.Employer);
    }

    [Fact]
    public void SocialSecurity_JustUnderTheBaseChargesOnlyTheLastDollar()
    {
        // 184,499 paid; 1 left. 1 x 6.2% = 0.062, rounded to 0.06.
        var tax = UsFicaFuta.SocialSecurity(Rates2026, 10000m, 184499m);

        Assert.Equal(1m, tax.TaxableWages);
        Assert.Equal(0.06m, tax.Employee);
    }

    [Theory]
    [InlineData(184500)]
    [InlineData(250000)]
    public void SocialSecurity_ChargesNothingOnceTheBaseIsReached(double before)
    {
        var tax = UsFicaFuta.SocialSecurity(Rates2026, 4000m, (decimal)before);

        Assert.Equal(0m, tax.TaxableWages);
        Assert.Equal(0m, tax.Employee);
        Assert.Equal(0m, tax.Employer);
    }

    [Fact]
    public void SocialSecurity_2027UsesTheHigherBase()
    {
        // Pub. 15 (2027) p. 30: base 192,300. 190,000 paid, so 2,300 of 5,000 is taxable. 2,300 x 6.2% = 142.60.
        var tax = UsFicaFuta.SocialSecurity(Rates2027, 5000m, 190000m);

        Assert.Equal(2300m, tax.TaxableWages);
        Assert.Equal(142.60m, tax.Employee);
    }

    [Fact]
    public void Medicare_ChargesBothSidesWithNoLimit()
    {
        // 5,000 x 1.45% = 72.50 each.
        var tax = UsFicaFuta.Medicare(Rates2026, 5000m, 0m);

        Assert.Equal(72.50m, tax.Employee);
        Assert.Equal(72.50m, tax.Employer);
        Assert.Equal(5000m, tax.TaxableWages);
    }

    [Fact]
    public void Medicare_AdditionalTaxOnlyOnThePartOver200000()
    {
        // 198,000 paid; 3,000 of the 5,000 is over 200,000. Employee: 72.50 + 0.9% x 3,000 (27.00) = 99.50. Employer: 72.50.
        var tax = UsFicaFuta.Medicare(Rates2026, 5000m, 198000m);

        Assert.Equal(99.50m, tax.Employee);
        Assert.Equal(72.50m, tax.Employer);
        Assert.Equal(5000m, tax.TaxableWages);
    }

    [Fact]
    public void Medicare_AdditionalTaxOnTheWholePaymentOnceOver200000()
    {
        // 2,000 x 1.45% = 29.00; plus 0.9% x 2,000 = 18.00; employee 47.00. Employer 29.00.
        var tax = UsFicaFuta.Medicare(Rates2026, 2000m, 250000m);

        Assert.Equal(47m, tax.Employee);
        Assert.Equal(29m, tax.Employer);
    }

    [Fact]
    public void Medicare_NoAdditionalTaxExactlyAtThe200000Mark()
    {
        // 195,000 paid and 5,000 now reaches exactly 200,000, which is not over it. 72.50 each.
        var tax = UsFicaFuta.Medicare(Rates2026, 5000m, 195000m);

        Assert.Equal(72.50m, tax.Employee);
    }

    [Fact]
    public void Futa_ChargesTheNetRateOnTheFirst7000()
    {
        // 6.0% - 5.4% = 0.6%; 3,000 x 0.6% = 18.00, paid by the employer only.
        var tax = UsFicaFuta.Futa(Rates2026, 3000m, 0m, "NY");

        Assert.Equal(0m, tax.Employee);
        Assert.Equal(18m, tax.Employer);
        Assert.Equal(3000m, tax.TaxableWages);
    }

    [Fact]
    public void Futa_StopsAt7000()
    {
        // 5,000 paid; 2,000 of the 4,000 is under 7,000. 2,000 x 0.6% = 12.00.
        var tax = UsFicaFuta.Futa(Rates2026, 4000m, 5000m, "NY");

        Assert.Equal(2000m, tax.TaxableWages);
        Assert.Equal(12m, tax.Employer);

        var done = UsFicaFuta.Futa(Rates2026, 4000m, 7000m, "NY");
        Assert.Equal(0m, done.TaxableWages);
        Assert.Equal(0m, done.Employer);
    }

    [Fact]
    public void Futa_PerRunAmountLeavesOutTheCreditReduction()
    {
        // California's reduction is not in the per-run tax: 7,000 x 0.6% = 42.00.
        var tax = UsFicaFuta.Futa(Rates2026, 10000m, 0m, "CA");

        Assert.Equal(7000m, tax.TaxableWages);
        Assert.Equal(42m, tax.Employer);
    }

    [Theory]
    [InlineData("CA")]
    [InlineData("ca")]
    public void FutaCreditReduction_AppliesTheListedStatesRateToTheYearsWages(string state)
    {
        // California 2026 final reduction 1.5% x 7,000 = 105.00.
        Assert.Equal(105m, UsFicaFuta.FutaCreditReduction(Rates2026, [7000m], state));
    }

    [Fact]
    public void FutaCreditReduction_CapsAtTheWageBaseAndSkipsUnlistedStates()
    {
        Assert.Equal(105m, UsFicaFuta.FutaCreditReduction(Rates2026, [20000m], "CA"));
        Assert.Equal(0m, UsFicaFuta.FutaCreditReduction(Rates2026, [7000m], "NY"));
        Assert.Equal(0m, UsFicaFuta.FutaCreditReduction(Rates2026, [7000m], ""));
        Assert.Equal(0m, UsFicaFuta.FutaCreditReduction(Rates2027, [7000m], "CA"));
    }

    [Fact]
    public void FutaCreditReduction_RoundsTheStatesTotalOnce()
    {
        // Schedule A (Form 940) for 2026: 3 x 6,999.17 = 20,997.51 x 1.5% = 314.96, where three rounded 104.99s would make 314.97.
        Assert.Equal(314.96m, UsFicaFuta.FutaCreditReduction(Rates2026, [6999.17m, 6999.17m, 6999.17m], "CA"));
        Assert.Equal(210m, UsFicaFuta.FutaCreditReduction(Rates2026, [7000m, 20000m], "CA"));
    }

    [Fact]
    public void Futa_UnlistedStateAndBlankStateGetNoReduction()
    {
        // Virgin Islands repaid its advance, so it is not listed. 7,000 x 0.6% = 42.00.
        Assert.Equal(42m, UsFicaFuta.Futa(Rates2026, 7000m, 0m, "VI").Employer);
        Assert.Equal(42m, UsFicaFuta.Futa(Rates2026, 7000m, 0m, "").Employer);
    }

    [Fact]
    public void Futa_2027HasNoCreditReductionsYet()
    {
        // The 2027 list is named by DOL in November 2027, so California is charged 0.6% x 7,000 = 42.00.
        Assert.Empty(Rates2027.Futa.CreditReductions);
        Assert.Equal(42m, UsFicaFuta.Futa(Rates2027, 7000m, 0m, "CA").Employer);
    }
}
