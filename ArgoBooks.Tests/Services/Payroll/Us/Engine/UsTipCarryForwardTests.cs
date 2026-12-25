using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.Engine;

/// <summary>Social Security and Medicare left short on tips are collected by later pays until the 10th of the next month, then written off (26 CFR 31.3102-3(a)(2)(i)).</summary>
public class UsTipCarryForwardTests
{
    private static readonly DateTime TipsPaid = new(2026, 7, 15);

    private static UsPayrollRateTable Texas() => Edition(State("TX", hasIncomeTax: false));

    private static UsPayResult Calculate(DateTime payDate, decimal basePay, UsYearToDate yearToDate, UsPayrollRateTable? rates = null,
        decimal card = 0m, decimal cash = 0m, UsEmployee? us = null)
    {
        UsPayInput input = Input(Employee("TX", us: us), rates ?? Texas(), basePay, yearToDate: yearToDate)
            with { PayDate = payDate, Amounts = new UsPayAmounts(basePay, 0m, 0m, 0m, 0m, 0m, card, cash) };
        return new UsPayrollEngine(new FakeStates()).Calculate(input);
    }

    private static PayRun Run(string id, DateTime payDate, decimal basePay, UsPayResult result, decimal cash) => new()
    {
        Id = id,
        PayDate = payDate,
        Status = PayRunStatus.Approved,
        Lines =
        [
            new PayRunLine
            {
                EmployeeId = "EMP-001",
                BasePay = basePay,
                GrossPay = result.GrossPay,
                NetPay = result.NetPay,
                Us = new UsPayLine
                {
                    CashTips = cash,
                    TaxedCashTips = result.TaxedCashTips,
                    Taxes = [.. result.Taxes],
                    Deductions = [.. result.Deductions],
                },
            },
        ],
    };

    /// <summary>20 of pay against 1,000 of cash tips leaves 43.53 of Social Security and 14.50 of Medicare short.</summary>
    private static PayRun ShortRun(DateTime payDate, string id = "PR-001") =>
        Run(id, payDate, 20m, Calculate(payDate, 20m, new UsYearToDate(), cash: 1000m), 1000m);

    private static (CompanyData Data, Employee Employee) Company(params PayRun[] runs)
    {
        Employee employee = Employee("TX");
        var data = new CompanyData();
        data.Employees.Add(employee);
        data.PayRuns.AddRange(runs);
        return (data, employee);
    }

    private static UsPayResult PayAfter(CompanyData data, Employee employee, DateTime payDate, decimal basePay, UsPayrollRateTable? rates = null)
    {
        rates ??= Texas();
        return Calculate(payDate, basePay, UsYearToDate.For(data, employee, payDate, null, rates), rates);
    }

    private static UsTaxLine Tax(UsPayResult result, string code) => Assert.Single(result.Taxes, t => t.Code == code);

    [Fact]
    public void LaterPayCollectsTheShortfallByTheTenth()
    {
        // 1,000 leaves 885.42 after 62.00 + 14.50 + 38.08; the 43.53 and 14.50 carried take it to 827.39.
        (CompanyData data, Employee employee) = Company(ShortRun(TipsPaid));

        UsPayResult result = PayAfter(data, employee, new DateTime(2026, 8, 10), 1000m);

        UsTaxLine ss = Tax(result, "social-security");
        Assert.Equal(105.53m, ss.Employee);
        Assert.Equal(43.53m, ss.CollectedForEarlier);
        Assert.Equal(62.00m, ss.Employer);
        UsTaxLine medicare = Tax(result, "medicare");
        Assert.Equal(29.00m, medicare.Employee);
        Assert.Equal(14.50m, medicare.CollectedForEarlier);
        Assert.Equal(827.39m, result.NetPay);
    }

    [Fact]
    public void ShortfallAfterTheTenthIsWrittenOff()
    {
        (CompanyData data, Employee employee) = Company(ShortRun(TipsPaid));

        UsPayResult result = PayAfter(data, employee, new DateTime(2026, 8, 11), 1000m);

        UsTaxLine ss = Tax(result, "social-security");
        Assert.Equal(43.53m, ss.WrittenOff);
        Assert.Equal(0m, ss.CollectedForEarlier);
        Assert.Equal(62.00m, ss.Employee);
        UsTaxLine medicare = Tax(result, "medicare");
        Assert.Equal(14.50m, medicare.WrittenOff);
        Assert.Equal(14.50m, medicare.Employee);
        Assert.Equal(885.42m, result.NetPay);
    }

    [Fact]
    public void SmallPayCollectsSocialSecurityFirst()
    {
        // 50 less 3.10 + 0.73 leaves 46.17: all 43.53 of Social Security, then 2.64 of the 14.50 Medicare.
        (CompanyData data, Employee employee) = Company(ShortRun(TipsPaid));

        UsPayResult result = PayAfter(data, employee, new DateTime(2026, 8, 10), 50m);

        Assert.Equal(43.53m, Tax(result, "social-security").CollectedForEarlier);
        Assert.Equal(2.64m, Tax(result, "medicare").CollectedForEarlier);
        Assert.Equal(0m, Tax(result, "medicare").WrittenOff);
        Assert.Equal(0m, result.NetPay);
    }

    [Fact]
    public void OpenShortfallCountsWhatWasCollected()
    {
        PayRun later = new()
        {
            Id = "PR-002",
            PayDate = new DateTime(2026, 7, 29),
            Status = PayRunStatus.Approved,
            Lines =
            [
                new PayRunLine
                {
                    EmployeeId = "EMP-001",
                    GrossPay = 300m,
                    Us = new UsPayLine
                    {
                        Taxes = [new UsTaxLine { Code = "social-security", Employee = 38.60m, Employer = 18.60m, TaxableWages = 300m, CollectedForEarlier = 20m }],
                    },
                },
            ],
        };
        (CompanyData data, Employee employee) = Company(ShortRun(TipsPaid), later);

        IReadOnlyList<UsTipShortfall> open = UsYearToDate.For(data, employee, new DateTime(2026, 8, 5), null).OpenTipShortfalls;

        Assert.Equal(new UsTipShortfall("social-security", TipsPaid, 23.53m), Assert.Single(open, s => s.Code == "social-security"));
        Assert.Equal(new UsTipShortfall("medicare", TipsPaid, 14.50m), Assert.Single(open, s => s.Code == "medicare"));
    }

    [Fact]
    public void VoidedRunGivesItsMonthTipsAndShortfallBack()
    {
        PayRun run = ShortRun(TipsPaid);
        (CompanyData data, Employee employee) = Company(run);

        Assert.NotNull(new UsPayrollService().Void(data, run));
        UsYearToDate ytd = UsYearToDate.For(data, employee, new DateTime(2026, 7, 29), null);

        Assert.Empty(ytd.OpenTipShortfalls);
        Assert.Equal(UsMonthTips.None, ytd.MonthTips);
    }

    [Fact]
    public void DecemberShortfallIsNotCarriedIntoTheNextYear()
    {
        (CompanyData data, Employee employee) = Company(ShortRun(new DateTime(2026, 12, 24)));

        UsPayResult result = PayAfter(data, employee, new DateTime(2027, 1, 8), 1000m,
            UsTestPayroll.Edition("2027-01", State("TX", hasIncomeTax: false)));

        Assert.All(result.Taxes, t => Assert.Equal(0m, t.CollectedForEarlier + t.WrittenOff));
    }

    [Fact]
    public void ShortfallsAreCollectedOldestFirst()
    {
        // 30 less 1.86 + 0.44 leaves 27.70: the 1 July Medicare's 10.00 first, then 17.70 of the 15 July Social Security.
        var ytd = new UsYearToDate
        {
            OpenTipShortfalls =
            [
                new UsTipShortfall("social-security", new DateTime(2026, 7, 15), 43.53m),
                new UsTipShortfall("medicare", new DateTime(2026, 7, 1), 10m),
            ],
        };

        UsPayResult result = Calculate(new DateTime(2026, 7, 29), 30m, ytd);

        Assert.Equal(10m, Tax(result, "medicare").CollectedForEarlier);
        Assert.Equal(17.70m, Tax(result, "social-security").CollectedForEarlier);
        Assert.Equal(0m, result.NetPay);
    }

    [Fact]
    public void ASameDayRunLeavesTheShortfallForALaterPay()
    {
        // A second run on 15 July has room but collects nothing for the first; the 29 July pay collects the 43.53 and 14.50 once.
        (CompanyData data, Employee employee) = Company(ShortRun(TipsPaid));
        UsPayResult sameDay = PayAfter(data, employee, TipsPaid, 1000m);
        Assert.All(sameDay.Taxes, t => Assert.Equal(0m, t.CollectedForEarlier + t.WrittenOff));
        data.PayRuns.Add(Run("PR-002", TipsPaid, 1000m, sameDay, 0m));

        DateTime later = new(2026, 7, 29);
        UsPayResult result = PayAfter(data, employee, later, 1000m);

        Assert.Equal(43.53m, Tax(result, "social-security").CollectedForEarlier);
        Assert.Equal(14.50m, Tax(result, "medicare").CollectedForEarlier);
        data.PayRuns.Add(Run("PR-003", later, 1000m, result, 0m));
        Assert.Empty(UsYearToDate.For(data, employee, new DateTime(2026, 8, 5), null).OpenTipShortfalls);
    }

    [Fact]
    public void ThisPaysOwnTipTaxesComeBeforeAnEarlierShortfall()
    {
        // 500 less 31.00 + 7.25 leaves 461.75; this pay's 100 cash tips take 6.20 + 1.45, leaving 454.10 for the 43.53 carried.
        var ytd = new UsYearToDate { OpenTipShortfalls = [new UsTipShortfall("social-security", new DateTime(2026, 7, 1), 43.53m)] };

        UsPayResult result = Calculate(new DateTime(2026, 7, 15), 500m, ytd, cash: 100m);

        UsTaxLine ss = Tax(result, "social-security");
        Assert.Equal(0m, ss.TipShortfall);
        Assert.Equal(43.53m, ss.CollectedForEarlier);
        Assert.Equal(80.73m, ss.Employee);
        Assert.Equal(410.57m, result.NetPay);
    }

    [Fact]
    public void RecalculateStoresTheTaxedTipsTheMonthCheckReads()
    {
        UsPayrollService service = UsTestPayroll.Service();
        Employee employee = Employee("TX");
        var data = new CompanyData();
        data.Employees.Add(employee);

        PayRun first = Draft(service, data, new DateTime(2026, 7, 1), 25m);
        Assert.Equal(25m, Assert.Single(first.Lines).Us!.TaxedCashTips);
        service.ApproveAndRecord(data, first);

        // The month's 25 is already taxed, so a second pay taxes only its own 5.
        PayRun second = Draft(service, data, new DateTime(2026, 7, 15), 5m);
        Assert.Equal(5m, Assert.Single(second.Lines).Us!.TaxedCashTips);

        // Voided, the first pay's tips leave the month with 5, under the minimum.
        Assert.NotNull(service.Void(data, first));
        service.Recalculate(data, second);
        Assert.Equal(0m, Assert.Single(second.Lines).Us!.TaxedCashTips);
    }

    private static PayRun Draft(UsPayrollService service, CompanyData data, DateTime payDate, decimal cash)
    {
        PayRun run = service.CreateDraft(data, payDate, payDate.AddDays(-13), payDate) ?? throw new InvalidOperationException("No edition.");
        PayRunLine line = Assert.Single(run.Lines);
        line.BasePay = 500m;
        line.Us!.CashTips = cash;
        service.Recalculate(data, run);
        data.PayRuns.Add(run);
        return run;
    }

    /// <summary>15 untaxed on 1 July, then 10 on 15 July taxes the month's 25; voiding the first leaves 25 taxed against 10.</summary>
    private static (CompanyData Data, Employee Employee) VoidedFirstOfTheMonth()
    {
        PayRun first = Run("PR-001", new DateTime(2026, 7, 1), 500m, Calculate(new DateTime(2026, 7, 1), 500m, new UsYearToDate(), cash: 15m), 15m);
        (CompanyData data, Employee employee) = Company(first);
        UsPayResult second = Calculate(new DateTime(2026, 7, 15), 500m, UsYearToDate.For(data, employee, new DateTime(2026, 7, 15), null),
            cash: 10m);
        Assert.Equal(25m, second.TaxedCashTips);
        data.PayRuns.Add(Run("PR-002", new DateTime(2026, 7, 15), 500m, second, 10m));
        Assert.NotNull(new UsPayrollService().Void(data, first));
        return (data, employee);
    }

    [Fact]
    public void AMonthLeftUnderTheMinimumByAVoidStaysUntaxed()
    {
        // 10 left plus 5 is 15, under 20, even though 25 was taxed.
        (CompanyData data, Employee employee) = VoidedFirstOfTheMonth();
        DateTime payDate = new(2026, 7, 29);
        UsYearToDate ytd = UsYearToDate.For(data, employee, payDate, null);

        Assert.Equal(new UsMonthTips(0m, 10m, 0m, 25m), ytd.MonthTips);
        Assert.Equal(0m, ytd.UntaxedTips);
        Assert.Equal(0m, Calculate(payDate, 500m, ytd, cash: 5m).TaxedCashTips);
    }

    [Fact]
    public void AMonthReachingTheMinimumAfterAVoidTaxesUpToItsTips()
    {
        // 10 left plus 30 is 40, of which 25 was taxed, so this pay taxes 15 and the month's taxed tips equal its tips.
        (CompanyData data, Employee employee) = VoidedFirstOfTheMonth();
        DateTime payDate = new(2026, 7, 29);

        UsPayResult result = Calculate(payDate, 500m, UsYearToDate.For(data, employee, payDate, null), cash: 30m);

        Assert.Equal(15m, result.TaxedCashTips);
    }

    public static TheoryData<decimal, decimal, decimal, decimal, decimal> Combinations()
    {
        var data = new TheoryData<decimal, decimal, decimal, decimal, decimal>();
        foreach (decimal basePay in new[] { 0m, 20m, 500m })
        foreach (decimal card in new[] { 0m, 50m })
        foreach (decimal cash in new[] { 0m, 19.99m, 600m })
        foreach (decimal k401 in new[] { 0m, 100m })
        foreach (decimal shortfall in new[] { 0m, 43.53m })
        {
            data.Add(basePay, card, cash, k401, shortfall);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Combinations))]
    public void TakeHomeNeverGoesBelowZero(decimal basePay, decimal card, decimal cash, decimal k401, decimal shortfall)
    {
        var us = new UsEmployee { Deductions = k401 > 0m ? [new UsDeduction { Kind = UsDeductionKind.Traditional401k, Amount = k401 }] : [] };
        var ytd = new UsYearToDate
        {
            OpenTipShortfalls = shortfall > 0m ? [new UsTipShortfall("social-security", new DateTime(2026, 7, 1), shortfall)] : [],
        };

        UsPayResult result = Calculate(PayDate, basePay, ytd, card: card, cash: cash, us: us);

        Assert.True(result.NetPay >= 0m, $"Net pay {result.NetPay}");
        Assert.InRange(Tax(result, "social-security").CollectedForEarlier, 0m, shortfall);
    }
}
