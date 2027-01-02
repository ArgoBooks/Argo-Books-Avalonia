using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.Engine;

/// <summary>Tips are wages for every tax once the month's reach 20 (Publication 15 section 6), and card tips are paid while cash tips are not.</summary>
public class UsTipWagesTests
{
    private static UsPayResult Pay(decimal basePay, decimal card = 0m, decimal cash = 0m, UsYearToDate? yearToDate = null,
        UsEmployee? us = null)
    {
        Employee employee = Employee("TX", us: us);
        UsPayInput input = Input(employee, Edition(State("TX", hasIncomeTax: false)), basePay, yearToDate: yearToDate)
            with { Amounts = new UsPayAmounts(basePay, 0m, 0m, 0m, 0m, 0m, card, cash) };
        return new UsPayrollEngine(new FakeStates()).Calculate(input);
    }

    private static UsTaxLine Tax(UsPayResult result, string code) => Assert.Single(result.Taxes, t => t.Code == code);

    private static PayRun Run(string id, DateTime payDate, decimal cash) => new()
    {
        Id = id,
        PayDate = payDate,
        Status = PayRunStatus.Approved,
        Lines = [new PayRunLine { EmployeeId = "EMP-001", GrossPay = cash, Us = new UsPayLine { CashTips = cash } }],
    };

    private static (CompanyData Data, Employee Employee) Company(params PayRun[] runs)
    {
        Employee employee = Employee("TX");
        var data = new CompanyData();
        data.Employees.Add(employee);
        data.PayRuns.AddRange(runs);
        return (data, employee);
    }

    [Fact]
    public void NoTipsGivesTodaysFigures()
    {
        // 1,000 x 6.2% = 62.00 and x 1.45% = 14.50; federal 38.08 on 1,000 biweekly; 1,000 - 114.58 = 885.42.
        UsPayResult result = Pay(1000m);

        Assert.Equal(62.00m, Tax(result, "social-security").Employee);
        Assert.Equal(14.50m, Tax(result, "medicare").Employee);
        Assert.Equal(38.08m, Tax(result, "federal").Employee);
        Assert.Equal(885.42m, result.NetPay);
        Assert.All(result.Taxes, t => Assert.Equal(0m, t.TipWages));
    }

    [Fact]
    public void CardTipsAreTaxedAndPaid()
    {
        // 600 x 6.2% = 37.20, x 1.45% = 8.70, FUTA x 0.6% = 3.60; 600 - 45.90 = 554.10 since card tips are paid on the check.
        UsPayResult result = Pay(500m, card: 100m);

        Assert.Equal(600m, result.GrossPay);
        Assert.Equal(37.20m, Tax(result, "social-security").Employee);
        Assert.Equal(8.70m, Tax(result, "medicare").Employee);
        Assert.Equal(0m, Tax(result, "federal").Employee);
        Assert.Equal(554.10m, result.NetPay);
        Assert.Equal(600m, Tax(result, "futa").TaxableWages);
        Assert.Equal(3.60m, Tax(result, "futa").Employer);
        Assert.Equal(100m, Tax(result, "social-security").TipWages);
        Assert.Equal(100m, result.TaxedCardTips);
    }

    [Fact]
    public void CashTipsAreTaxedButNotPaid()
    {
        // Same taxes as card tips, but the employee already holds the 100: 500 - 45.90 = 454.10.
        UsPayResult result = Pay(500m, cash: 100m);

        Assert.Equal(600m, result.GrossPay);
        Assert.Equal(37.20m, Tax(result, "social-security").Employee);
        Assert.Equal(8.70m, Tax(result, "medicare").Employee);
        Assert.Equal(454.10m, result.NetPay);
        Assert.Equal(100m, result.TaxedCashTips);
    }

    [Fact]
    public void MonthUnderTwentyIsNotTaxed()
    {
        // Under 20 in the month: 500 x 6.2% = 31.00 and x 1.45% = 7.25; 500 - 38.25 = 461.75.
        UsPayResult result = Pay(500m, cash: 19.99m);

        Assert.Equal(519.99m, result.GrossPay);
        Assert.Equal(31.00m, Tax(result, "social-security").Employee);
        Assert.Equal(7.25m, Tax(result, "medicare").Employee);
        Assert.Equal(461.75m, result.NetPay);
        Assert.Equal(0m, result.TaxedCashTips);
    }

    [Fact]
    public void MonthReachingTwentyIsTaxed()
    {
        // 520 x 6.2% = 32.24.
        UsTaxLine ss = Tax(Pay(500m, cash: 20m), "social-security");

        Assert.Equal(520m, ss.TaxableWages);
        Assert.Equal(32.24m, ss.Employee);
    }

    [Fact]
    public void PayReachingTwentyTaxesTheMonthsEarlierTips()
    {
        // 15 untaxed on 1 July plus 10 now makes 25: 525 x 6.2% = 32.55, x 1.45% = 7.61; 500 - 40.16 = 459.84.
        (CompanyData data, Employee employee) = Company(Run("PR-001", new DateTime(2026, 7, 1), 15m));

        UsPayResult result = Pay(500m, cash: 10m, yearToDate: UsYearToDate.For(data, employee, PayDate, null));

        Assert.Equal(25m, result.TaxedCashTips);
        Assert.Equal(32.55m, Tax(result, "social-security").Employee);
        Assert.Equal(7.61m, Tax(result, "medicare").Employee);
        Assert.Equal(510m, result.GrossPay);
        Assert.Equal(459.84m, result.NetPay);
    }

    [Fact]
    public void EarlierMonthTipsDoNotCount()
    {
        (CompanyData data, Employee employee) = Company(Run("PR-001", new DateTime(2026, 6, 30), 15m));

        UsPayResult result = Pay(500m, cash: 10m, yearToDate: UsYearToDate.For(data, employee, PayDate, null));

        Assert.Equal(0m, result.TaxedCashTips);
    }

    [Fact]
    public void TipsUseTheAggregateMethod()
    {
        // The 300 joins the 1,000 as regular wages, so federal is the percentage method on 1,300 biweekly.
        Assert.Equal(72.15m, Tax(Pay(1000m, cash: 300m), "federal").Employee);
    }

    [Fact]
    public void PercentDeductionLeavesOutCashTips()
    {
        // 10% of the 500 base and 100 card tips the business pays; the 300 cash tips never passed through it.
        var us = new UsEmployee
        {
            Deductions = [new UsDeduction { Kind = UsDeductionKind.Traditional401k, Amount = 10m, IsPercentOfGross = true }],
        };

        UsPayResult result = Pay(500m, card: 100m, cash: 300m, us: us);

        Assert.Equal(60.00m, Assert.Single(result.Deductions).Amount);
    }

    [Fact]
    public void AdditionalMedicareCountsTips()
    {
        // 700 x 1.45% = 10.15 each; 200,200 passes 200,000 by 200, so the employee adds 200 x 0.9% = 1.80.
        var ytd = new UsYearToDate { TaxableWages = new Dictionary<string, decimal> { ["medicare"] = 199500m } };

        UsTaxLine medicare = Tax(Pay(300m, cash: 400m, yearToDate: ytd), "medicare");

        Assert.Equal(10.15m, medicare.Employer);
        Assert.Equal(11.95m, medicare.Employee);
    }

    [Fact]
    public void CollectByIsTheTenthOfNextMonth()
    {
        Assert.Equal(new DateTime(2026, 8, 10), UsTips.CollectBy(new DateTime(2026, 7, 15)));
        Assert.Equal(new DateTime(2026, 12, 31), UsTips.CollectBy(new DateTime(2026, 12, 4)));
    }

    [Fact]
    public void VoidedRunCancelsItsMonthTips()
    {
        PayRun run = Run("PR-001", new DateTime(2026, 7, 1), 15m);
        (CompanyData data, Employee employee) = Company(run);

        Assert.NotNull(new UsPayrollService().Void(data, run));

        Assert.Equal(0m, UsYearToDate.For(data, employee, PayDate, null).MonthTips.Cash);
    }
}
