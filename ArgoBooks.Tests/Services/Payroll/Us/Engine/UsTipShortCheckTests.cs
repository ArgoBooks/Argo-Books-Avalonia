using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.Engine;

/// <summary>A check too small for the tax on the tips collects in the IRS order (Publication 15 section 6) and records the rest.</summary>
public class UsTipShortCheckTests
{
    private static UsPayResult Pay(decimal basePay, decimal cash, UsEmployee? us = null, UsStateRates? texas = null,
        UsYearToDate? yearToDate = null)
    {
        UsPayInput input = Input(Employee("TX", us: us), Edition(texas ?? State("TX", hasIncomeTax: false)), basePay, yearToDate: yearToDate)
            with { Amounts = new UsPayAmounts(basePay, 0m, 0m, 0m, 0m, 0m, 0m, cash) };
        return new UsPayrollEngine(new FakeStates()).Calculate(input);
    }

    private static UsTaxLine Tax(UsPayResult result, string code) => Assert.Single(result.Taxes, t => t.Code == code);

    [Fact]
    public void TipTaxComesAfterIncomeTaxWhenRoomRunsOut()
    {
        // 50 less 3.10 + 0.73 leaves 46.17; the tips' 37.20 and 8.70 leave 0.27 of federal's 3.08 on 650.
        UsPayResult result = Pay(50m, 600m);

        Assert.Equal(40.30m, Tax(result, "social-security").Employee);
        Assert.Equal(9.43m, Tax(result, "medicare").Employee);
        Assert.Equal(0.27m, Tax(result, "federal").Employee);
        Assert.Equal(2.81m, Tax(result, "federal").Uncollected);
        Assert.Equal(0m, result.NetPay);
    }

    [Fact]
    public void SocialSecurityShortfallIsCarried()
    {
        // 20 less 1.24 + 0.29 leaves 18.47 of the tips' 62.00 Social Security; their 14.50 Medicare and federal's 40.08 get nothing.
        UsPayResult result = Pay(20m, 1000m);

        UsTaxLine ss = Tax(result, "social-security");
        Assert.Equal(19.71m, ss.Employee);
        Assert.Equal(63.24m, ss.Employer);
        Assert.Equal(1020m, ss.TaxableWages);
        Assert.Equal(1000m, ss.TipWages);
        Assert.Equal(43.53m, ss.TipShortfall);
        UsTaxLine medicare = Tax(result, "medicare");
        Assert.Equal(0.29m, medicare.Employee);
        Assert.Equal(14.79m, medicare.Employer);
        Assert.Equal(14.50m, medicare.TipShortfall);
        Assert.Equal(40.08m, Tax(result, "federal").Uncollected);
        Assert.Equal(0m, Tax(result, "federal").Employee);
        Assert.Equal(0m, result.NetPay);
    }

    [Fact]
    public void DeductionsComeBeforeTipTaxes()
    {
        // 200 less 100 of 401(k) and 15.30 of FICA leaves 84.70 of the tips' 124.00 Social Security; Medicare 29.00 and federal 168.15 on 2,100 get nothing.
        var us = new UsEmployee { Deductions = [new UsDeduction { Kind = UsDeductionKind.Traditional401k, Amount = 100m }] };

        UsPayResult result = Pay(200m, 2000m, us);

        UsDeductionLine k = Assert.Single(result.Deductions);
        Assert.Equal(100m, k.Amount);
        Assert.Equal(0m, k.ReducedBy);
        Assert.Equal(39.30m, Tax(result, "social-security").TipShortfall);
        Assert.Equal(29.00m, Tax(result, "medicare").TipShortfall);
        Assert.Equal(168.15m, Tax(result, "federal").Uncollected);
        Assert.Equal(0m, result.NetPay);
    }

    [Fact]
    public void ProgramShareComesAfterSocialSecurity()
    {
        // 40 less 2.48 + 0.58 + 4.00 leaves 32.94; the tips' 12.40 and 2.90 leave 17.64 of the program's 20.00.
        UsStateRates texas = State("TX", hasIncomeTax: false);
        texas.Programs = [new UsProgramRates { Code = "test", Name = "Test program", EmployeeRate = 0.10m }];

        UsPayResult result = Pay(40m, 200m, texas: texas);

        UsTaxLine program = Tax(result, UsTaxCodes.Program("TX", "test"));
        Assert.Equal(21.64m, program.Employee);
        Assert.Equal(2.36m, program.Uncollected);
        Assert.Equal(0m, Tax(result, "social-security").TipShortfall);
        Assert.Equal(0m, Tax(result, "medicare").TipShortfall);
        Assert.Equal(0m, result.NetPay);
    }

    [Fact]
    public void StateTipTaxComesAfterFederal()
    {
        // 100 less 6.20 + 1.45 + 4.00 leaves 88.35; the tips' 62.00 and 14.50 leave 11.85 of federal's 48.15 and none of the state's 40.00.
        UsPayInput input = Input(Employee("CA"), UsTestPayroll.Edition("2026-07"), 100m)
            with { Amounts = new UsPayAmounts(100m, 0m, 0m, 0m, 0m, 0m, 0m, 1000m) };

        UsPayResult result = UsTestPayroll.Engine().Calculate(input);

        UsTaxLine federal = Tax(result, "federal");
        Assert.Equal(11.85m, federal.Employee);
        Assert.Equal(36.30m, federal.Uncollected);
        UsTaxLine state = Tax(result, UsTaxCodes.State("CA"));
        Assert.Equal(4.00m, state.Employee);
        Assert.Equal(40.00m, state.Uncollected);
        Assert.Equal(0m, result.NetPay);
    }

    [Fact]
    public void AdditionalMedicareIsNotCarried()
    {
        // 1,020 x 1.45% = 14.79, of which the tips' 14.50 is carried; 920 over 200,000 x 0.9% = 8.28 is dropped.
        var ytd = new UsYearToDate { TaxableWages = new Dictionary<string, decimal> { [UsTaxCodes.Medicare] = 199900m } };

        UsPayResult result = Pay(20m, 1000m, yearToDate: ytd);

        UsTaxLine medicare = Tax(result, "medicare");
        Assert.Equal(0.29m, medicare.Employee);
        Assert.Equal(14.50m, medicare.TipShortfall);
        Assert.Equal(8.28m, medicare.Uncollected);
        Assert.Equal(0m, result.NetPay);
    }

    private static UsPayResult ResidentCredit(decimal basePay, decimal cash, decimal homeFixed, UsEmployee? us = null)
    {
        UsStateRates md = State("MD");
        md.ResidentCredit = true;
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("DE", 0.04m), new FixedPlusRate("MD", homeFixed, 0.01m)), new FakeLocals());
        UsPayInput input = Input(Employee("DE", "MD", us), Edition(State("DE"), md), basePay)
            with { Amounts = new UsPayAmounts(basePay, 0m, 0m, 0m, 0m, 0m, 0m, cash) };
        return engine.Calculate(input);
    }

    [Fact]
    public void AResidentCreditDropOnlyFollowsTheWorkStateTaxCollected()
    {
        // Without tips DE 4.00 and MD 5 + 1.00 - 4.00 = 2.00 leave 86.35, the tips' 62.00 + 14.50 leave 9.85, and DE's 40.00 takes that and MD's 2.00 drop.
        UsPayResult result = ResidentCredit(100m, 1000m, 5m, new UsEmployee { W4 = new UsW4 { Exempt = true } });

        UsTaxLine delaware = Tax(result, UsTaxCodes.State("DE"));
        UsTaxLine maryland = Tax(result, UsTaxCodes.State("MD"));
        Assert.Equal(15.85m, delaware.Employee);
        Assert.Equal(28.15m, delaware.Uncollected);
        Assert.Equal(0m, maryland.Employee);
        Assert.Equal(0m, maryland.Uncollected);
        Assert.Equal(0m, result.NetPay);
    }

    [Fact]
    public void AResidentCreditDropWaitsForTheWorkStateWhenNothingIsLeft()
    {
        // As above with federal: its 48.15 takes the 9.85, so Delaware has only Maryland's 2.00 to take and Maryland goes to 0; the states keep 6.00.
        UsPayResult result = ResidentCredit(100m, 1000m, 5m);

        UsTaxLine delaware = Tax(result, UsTaxCodes.State("DE"));
        Assert.Equal(9.85m, Tax(result, "federal").Employee);
        Assert.Equal(6.00m, delaware.Employee);
        Assert.Equal(38.00m, delaware.Uncollected);
        Assert.Equal(0m, Tax(result, UsTaxCodes.State("MD")).Employee);
        Assert.Equal(0m, result.NetPay);
    }

    [Fact]
    public void AResidentCreditDropOnACheckThatCoversTheTipsGivesTheFullFigures()
    {
        // 120 of wages: Delaware 4.80, Maryland 10 + 1.20 - 4.80 = 6.40, FICA 7.44 + 1.74; 100 - 20.38 = 79.62.
        UsPayResult result = ResidentCredit(100m, 20m, 10m);

        Assert.Equal(4.80m, Tax(result, UsTaxCodes.State("DE")).Employee);
        Assert.Equal(6.40m, Tax(result, UsTaxCodes.State("MD")).Employee);
        Assert.Equal(79.62m, result.NetPay);
    }

    [Fact]
    public void ACheckThatCoversTheTipsCollectsEverything()
    {
        // 1,000 base and 300 cash: 80.60 + 18.85 + 72.15 all come out of 1,000, leaving 828.40.
        UsPayResult result = Pay(1000m, 300m);

        Assert.All(result.Taxes, t => Assert.Equal(0m, t.TipShortfall + t.Uncollected));
        Assert.Equal(80.60m, Tax(result, "social-security").Employee);
        Assert.Equal(18.85m, Tax(result, "medicare").Employee);
        Assert.Equal(72.15m, Tax(result, "federal").Employee);
        Assert.Equal(828.40m, result.NetPay);
    }

    /// <summary>Withholds a fixed amount plus a flat rate, so a resident credit's excess over a flat-rate work state shrinks as wages grow.</summary>
    private sealed class FixedPlusRate(string state, decimal fixedAmount, decimal rate) : IUsStateWithholding
    {
        public string State => state;

        public bool IsImplemented => true;

        public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

        public decimal Withhold(UsStateWithholdingInput input) => fixedAmount + Round((input.Wages + input.SupplementalWages) * rate);
    }
}
