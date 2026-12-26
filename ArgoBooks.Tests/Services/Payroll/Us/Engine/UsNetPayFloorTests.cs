using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.Engine;

/// <summary>Deductions give way, last first, so take-home pay never goes below zero.</summary>
public class UsNetPayFloorTests
{
    private static UsPayResult Pay(decimal basePay, params UsDeduction[] deductions) => Pay(basePay, new UsW4(), deductions);

    private static UsPayResult Pay(decimal basePay, UsW4 w4, params UsDeduction[] deductions) =>
        new UsPayrollEngine(new FakeStates()).Calculate(Input(
            Employee(work: "TX", us: new UsEmployee { W4 = w4, Deductions = [.. deductions] }),
            Edition(State("TX", hasIncomeTax: false)),
            basePay));

    private static UsDeduction Deduction(UsDeductionKind kind, decimal amount) => new() { Kind = kind, Amount = amount };

    [Fact]
    public void TheLastDeductionIsReducedUntilTakeHomePayIsZero()
    {
        // Section 125 at x leaves 50 - x, less 7.65% of the 150 - x FICA wages: x = 41.72 gives 50 - 41.72 - (6.71 + 1.57) = 0.00, and 41.73 gives -0.01.
        UsPayResult result = Pay(150m,
            Deduction(UsDeductionKind.Traditional401k, 100m),
            Deduction(UsDeductionKind.Section125Health, 50m));

        Assert.Equal(0m, result.NetPay);
        Assert.Equal(100m, result.Deductions[0].Amount);
        Assert.Equal(0m, result.Deductions[0].ReducedBy);
        Assert.Equal(41.72m, result.Deductions[1].Amount);
        Assert.Equal(8.28m, result.Deductions[1].ReducedBy);
        Assert.Equal(6.71m, Assert.Single(result.Taxes, t => t.Code == "social-security").Employee);
        Assert.Equal(1.57m, Assert.Single(result.Taxes, t => t.Code == "medicare").Employee);
    }

    [Fact]
    public void WhenTheLastDeductionIsNotEnoughTheOneBeforeItGivesWayToo()
    {
        // With no Section 125, FICA on 150 is 9.30 + 2.18 = 11.48, so the 401(k) can keep 150 - 11.48 = 138.52.
        UsPayResult result = Pay(150m,
            Deduction(UsDeductionKind.Traditional401k, 140m),
            Deduction(UsDeductionKind.Section125Health, 10m));

        Assert.Equal(0m, result.NetPay);
        Assert.Equal(138.52m, result.Deductions[0].Amount);
        Assert.Equal(1.48m, result.Deductions[0].ReducedBy);
        Assert.Equal(0m, result.Deductions[1].Amount);
        Assert.Equal(10m, result.Deductions[1].ReducedBy);
    }

    [Fact]
    public void TheFederalExtraWithholdingIsCutOnceNoDeductionIsLeft()
    {
        // 20 of pay: FICA 1.24 + 0.29 = 1.53 and federal 50.00 of step 4(c) only; 20 - 1.53 = 18.47 is all the federal line can keep.
        UsPayResult result = Pay(20m, new UsW4 { ExtraWithholding = 50m });

        UsTaxLine federal = Assert.Single(result.Taxes, t => t.Code == "federal");
        Assert.Equal(0m, result.NetPay);
        Assert.Equal(18.47m, federal.Employee);
        Assert.Equal(31.53m, federal.ReducedBy);
    }

    [Fact]
    public void DeductionsGiveWayBeforeTheExtraWithholding()
    {
        // The 10 of 401(k) goes first, leaving the federal line 20 - 1.53 = 18.47 of its 50.00.
        UsPayResult result = Pay(20m, new UsW4 { ExtraWithholding = 50m }, Deduction(UsDeductionKind.Traditional401k, 10m));

        Assert.Equal(0m, result.NetPay);
        Assert.Equal(10m, Assert.Single(result.Deductions).ReducedBy);
        Assert.Equal(31.53m, Assert.Single(result.Taxes, t => t.Code == "federal").ReducedBy);
    }

    [Fact]
    public void TheStatesAdditionalWithholdingIsCutBeforeTheFederalExtra()
    {
        // 20 at the fake 2% is 0.40 plus 30.00 additional; all 30.00 goes, then 20 - 0.40 - 1.53 = 18.07 is left for federal's 50.00.
        var us = new UsEmployee { W4 = new UsW4 { ExtraWithholding = 50m }, StateForm = new UsStateForm { AdditionalWithholding = 30m } };

        UsPayResult result = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("NJ", 0.02m)))
            .Calculate(Input(Employee("NJ", us: us), Edition(State("NJ")), 20m));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:NJ");
        UsTaxLine federal = Assert.Single(result.Taxes, t => t.Code == "federal");
        Assert.Equal(0m, result.NetPay);
        Assert.Equal(0.40m, state.Employee);
        Assert.Equal(30m, state.ReducedBy);
        Assert.Equal(18.07m, federal.Employee);
        Assert.Equal(31.93m, federal.ReducedBy);
    }

    [Fact]
    public void AFlatLocalFeeGivesWayAfterTheFederalExtra()
    {
        // A 520 a year services tax is 20.00 a pay; federal's 10.00 extra goes first, then 20 - 1.53 = 18.47 is left for the fee.
        UsPayrollRateTable rates = Edition(State("PA"));
        var fee = new UsLocalAreaRates
        {
            Id = "PA-TEST-LST", State = "PA", Name = "Test LST", Kind = "lst", Family = "pa-lst",
            FlatAmount = 520m, FlatPer = "year", Threshold = 0m, CollectorId = "PA-COL-TEST",
        };
        rates.LocalAreas.Add(fee);
        rates.Collectors.Add(new UsCollector { Id = "PA-COL-TEST", Name = "Test collector" });
        var us = new UsEmployee { W4 = new UsW4 { ExtraWithholding = 10m }, WorkLocalAreaIds = ["PA-TEST-LST"] };

        UsPayResult result = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("PA", 0m)), new FakeLocals(new PaLocalTax()))
            .Calculate(Input(Employee("PA", us: us), rates, 20m));

        UsTaxLine local = Assert.Single(result.Taxes, t => t.Code == "local:PA-TEST-LST");
        Assert.Equal(0m, result.NetPay);
        Assert.Equal(10m, Assert.Single(result.Taxes, t => t.Code == "federal").ReducedBy);
        Assert.Equal(18.47m, local.Employee);
        Assert.Equal(1.53m, local.ReducedBy);
    }

    [Fact]
    public void AnExtraTheFederalLineDoesNotCarryIsTriedOnceAndTheFeeGivesWay()
    {
        // An exempt W-4 withholds nothing, its 50.00 extra included; one pass shows that, and the 20.00 fee keeps 20 - 1.53 = 18.47.
        UsPayrollRateTable rates = Edition(State("PA"));
        rates.LocalAreas.Add(new UsLocalAreaRates
        {
            Id = "PA-TEST-LST", State = "PA", Name = "Test LST", Kind = "lst", Family = "pa-lst",
            FlatAmount = 520m, FlatPer = "year", Threshold = 0m, CollectorId = "PA-COL-TEST",
        });
        var pa = new FakeStateWithholding("PA", 0m);
        var us = new UsEmployee { W4 = new UsW4 { Exempt = true, ExtraWithholding = 50m }, WorkLocalAreaIds = ["PA-TEST-LST"] };

        UsPayResult result = new UsPayrollEngine(new FakeStates(pa), new FakeLocals(new PaLocalTax()))
            .Calculate(Input(Employee("PA", us: us), rates, 20m));

        Assert.Equal(0m, result.NetPay);
        Assert.Equal(0m, Assert.Single(result.Taxes, t => t.Code == "federal").ReducedBy);
        Assert.Equal(1.53m, Assert.Single(result.Taxes, t => t.Code == "local:PA-TEST-LST").ReducedBy);
        Assert.Equal(2, pa.Calls);
    }

    [Fact]
    public void APayThatCoversItsDeductionsKeepsThemWhole()
    {
        // 1,000 less 100 of 401(k), FICA 76.50 and federal tax: well above zero.
        UsPayResult result = Pay(1000m, Deduction(UsDeductionKind.Traditional401k, 100m));

        UsDeductionLine line = Assert.Single(result.Deductions);
        Assert.Equal(100m, line.Amount);
        Assert.Equal(0m, line.ReducedBy);
        Assert.True(result.NetPay > 0m);
    }
}
