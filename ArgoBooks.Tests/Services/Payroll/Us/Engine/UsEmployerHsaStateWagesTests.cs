using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.Engine;

/// <summary>The employer's HSA contribution is wages for a state that taxes HSA contributions.</summary>
public class UsEmployerHsaStateWagesTests
{
    private static UsStateRates TaxesHsa(string code)
    {
        UsStateRates state = State(code);
        state.DeductionTaxability["Hsa"] = new UsTaxabilityOverride { State = false };
        return state;
    }

    private static Employee WithEmployerHsa(string work = "NJ") =>
        Employee(work: work, us: new UsEmployee { EmployerHsaPerPeriod = 100m });

    [Fact]
    public void AStateThatTaxesHsaContributionsWithholdsOnTheEmployersToo()
    {
        // 1,000 of pay and 100 of employer HSA at the fake 2%: 1,100 x 2% = 22.00.
        var nj = new FakeStateWithholding("NJ", 0.02m);

        UsPayResult result = new UsPayrollEngine(new FakeStates(nj)).Calculate(Input(WithEmployerHsa(), Edition(TaxesHsa("NJ")), 1000m));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:NJ");
        Assert.Equal(1100m, state.TaxableWages);
        Assert.Equal(22.00m, state.Employee);
        Assert.Equal(1100m, nj.Last!.Wages);
        Assert.Equal(1000m, Assert.Single(result.Taxes, t => t.Code == "sui:NJ").TaxableWages);
        Assert.Equal(1000m, Assert.Single(result.Taxes, t => t.Code == "federal").TaxableWages);
        Assert.Equal(1000m, result.GrossPay);
    }

    [Fact]
    public void AStateThatFollowsTheFederalRuleLeavesTheEmployersHsaOut()
    {
        var nj = new FakeStateWithholding("NJ", 0.02m);

        UsPayResult result = new UsPayrollEngine(new FakeStates(nj)).Calculate(Input(WithEmployerHsa(), Edition(State("NJ")), 1000m));

        Assert.Equal(1000m, Assert.Single(result.Taxes, t => t.Code == "state:NJ").TaxableWages);
    }

    [Fact]
    public void TheLocalTaxIsGivenTheStateWagesWithTheEmployersHsa()
    {
        var local = new FakeLocalTax("NJ", 0m);

        new UsPayrollEngine(new FakeStates(new FakeStateWithholding("NJ", 0.02m)), new FakeLocals(local))
            .Calculate(Input(WithEmployerHsa(), Edition(TaxesHsa("NJ")), 1000m));

        Assert.Equal(1100m, local.Last!.StateWages);
        Assert.Equal(1000m, local.Last.Wages);
    }

    [Theory]
    [InlineData("2026-07", "CA")]
    [InlineData("2026-07", "NJ")]
    [InlineData("2027-01", "CA")]
    [InlineData("2027-01", "NJ")]
    public void CaliforniaAndNewJerseyWagesIncludeTheEmployersHsa(string edition, string code)
    {
        // NJ-WT p. 6 leaves out Archer MSAs but not HSAs; California keeps HSA contributions in PIT wages (R&TC 17131.4, EY Tax News 2026-0665). 2,000 + 100.
        UsPayResult result = new UsPayrollEngine().Calculate(new UsPayInput(
            WithEmployerHsa(code), new UsPayAmounts(2000m, 0m, 0m, 0m, 0m, 0m), edition == "2027-01" ? new DateTime(2027, 1, 15) : PayDate, 26, null,
            UsTestEditions.Load(edition), new UsYearToDate(), 5, 0m));

        Assert.Equal(2100m, Assert.Single(result.Taxes, t => t.Code == $"state:{code}").TaxableWages);
    }
}
