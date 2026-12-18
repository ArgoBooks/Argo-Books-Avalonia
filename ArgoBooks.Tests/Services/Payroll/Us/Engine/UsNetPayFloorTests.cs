using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.Engine;

/// <summary>Deductions give way, last first, so take-home pay never goes below zero.</summary>
public class UsNetPayFloorTests
{
    private static UsPayResult Pay(decimal basePay, params UsDeduction[] deductions) =>
        new UsPayrollEngine(new FakeStates()).Calculate(Input(
            Employee(work: "TX", us: new UsEmployee { Deductions = [.. deductions] }),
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
