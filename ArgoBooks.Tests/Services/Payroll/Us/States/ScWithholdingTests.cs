using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// SC WH-1603F: annual pay - 5,000 per allowance (2,250 in 2027) - 10% of pay capped at 7,500 (3,750 in 2027), both only with one or more allowances; then the addition method; / periods.
public class ScWithholdingTests
{
    private static readonly DateTime August = new(2026, 8, 14);
    private static readonly DateTime February = new(2027, 2, 12);

    private static UsStateForm Form(int allowances)
    {
        var form = new UsStateForm();
        form.Fields[UsStateForm.AllowancesKey] = allowances.ToString();
        return form;
    }

    private static decimal Withhold(decimal wages, int periods, int allowances, decimal supplemental = 0m, bool y2027 = false, string? status = null)
    {
        DateTime date = y2027 ? February : August;
        UsStateRates rates = UsTestEditions.Load(y2027 ? "2027-01" : "2026-07").StateFor("SC", date)!;
        UsStateForm form = Form(allowances);
        if (status != null)
        {
            form.Fields[UsStateForm.FilingStatusKey] = status;
        }

        return new ScWithholding().Withhold(new UsStateWithholdingInput(
            rates, wages, supplemental, periods, date, form, new UsW4(), 0m, 0m, 0m, 0m, true, "SC"));
    }

    [Fact]
    public void IsImplementedAndKnowsItsState()
    {
        var sc = new ScWithholding();
        Assert.True(sc.IsImplemented);
        Assert.Equal("SC", sc.State);
    }

    [Fact]
    public void GuideExample_2026_Weekly750_ThreeAllowances()
    {
        // Guide: 39,000 - 15,000 - 3,900 = 20,100; (20,100 - 18,230) x 6% + 437.70 = 549.90; / 52 = 10.58.
        Assert.Equal(10.58m, Withhold(750m, 52, 3));
    }

    [Fact]
    public void GuideExample_2027_Weekly1000_ThreeAllowances()
    {
        // Guide: 52,000 - 6,750 - 3,750 = 41,500; (41,500 - 19,000) x 5.21% + 378.10 = 1,550.35; / 52 = 29.81.
        Assert.Equal(29.81m, Withhold(1000m, 52, 3, y2027: true));
    }

    [Fact]
    public void Biweekly_NoAllowances_TakesNeitherDeduction()
    {
        // 1,500 x 26 = 39,000 taxable; (39,000 - 18,230) x 6% = 1,246.20; + 437.70 = 1,683.90; / 26 = 64.7653.
        Assert.Equal(64.77m, Withhold(1500m, 26, 0));
    }

    [Fact]
    public void Monthly_OneAllowance_MiddleBracket()
    {
        // 2,000 x 12 = 24,000; - 5,000 - 2,400 (10%) = 16,600; (16,600 - 3,640) x 3% = 388.80; / 12 = 32.40.
        Assert.Equal(32.40m, Withhold(2000m, 12, 1));
    }

    [Fact]
    public void SemiMonthly_TopBracket_StandardDeductionCapped()
    {
        // 5,000 x 24 = 120,000; - 10,000 - 7,500 (10% would be 12,000) = 102,500; (102,500 - 18,230) x 6% = 5,056.20; + 437.70 = 5,493.90; / 24 = 228.9125.
        Assert.Equal(228.91m, Withhold(5000m, 24, 2));
    }

    [Fact]
    public void Weekly_WageTooLowToWithhold()
    {
        // 100 x 52 = 5,200; - 5,000 - 520 is below zero.
        Assert.Equal(0m, Withhold(100m, 52, 1));
    }

    [Fact]
    public void Weekly_JustAboveTheFirstBracket()
    {
        // 300 x 52 = 15,600; - 5,000 - 1,560 = 9,040; (9,040 - 3,640) x 3% = 162.00; / 52 = 3.1154.
        Assert.Equal(3.12m, Withhold(300m, 52, 1));
    }

    [Fact]
    public void Biweekly_BonusIsWithheldWithTheRegularWages()
    {
        // The guide has no separate bonus rate: (1,500 + 500) x 26 = 52,000; - 10,000 - 5,200 = 36,800; (36,800 - 18,230) x 6% = 1,114.20; + 437.70 = 1,551.90; / 26 = 59.688.
        Assert.Equal(59.69m, Withhold(1500m, 26, 2, supplemental: 500m));
    }

    [Fact]
    public void FilingStatusDoesNotChangeTheFormula()
    {
        Assert.Equal(10.58m, Withhold(750m, 52, 3, status: "marriedHigherSingle"));
        Assert.Equal(10.58m, Withhold(750m, 52, 3, status: "married"));
    }

    [Fact]
    public void Biweekly_2027_NoAllowances()
    {
        // 39,000; (39,000 - 19,000) x 5.21% = 1,042.00; + 378.10 = 1,420.10; / 26 = 54.6192.
        Assert.Equal(54.62m, Withhold(1500m, 26, 0, y2027: true));
    }

    [Fact]
    public void Monthly_2027_OneAllowance_FirstBracket()
    {
        // 18,000 - 2,250 - 1,800 (10%) = 13,950; x 1.99% = 277.605; / 12 = 23.13375.
        Assert.Equal(23.13m, Withhold(1500m, 12, 1, y2027: true));
    }

    [Fact]
    public void Weekly_2027_WageUnderTheAllowance_WithholdsNothing()
    {
        // 40 x 52 = 2,080, below the 2,250 allowance.
        Assert.Equal(0m, Withhold(40m, 52, 1, y2027: true));
    }

    [Fact]
    public void Biweekly_2027_TopBracket_SciadCapped()
    {
        // 4,000 x 26 = 104,000; - 4,500 (2 allowances) - 3,750 (10% would be 10,400) = 95,750; (95,750 - 19,000) x 5.21% = 3,998.675; + 378.10 = 4,376.775; / 26 = 168.3375.
        Assert.Equal(168.34m, Withhold(4000m, 26, 2, y2027: true));
    }

    [Fact]
    public void FormFields_FollowTheScW4()
    {
        IReadOnlyList<UsStateFormField> fields = new ScWithholding().FormFields;
        Assert.Equal(["filingStatus", "allowances"], fields.Select(f => f.Key));
        Assert.Equal(["single", "married", "marriedHigherSingle"], fields[0].Options!.Select(o => o.Key));
        Assert.Equal(UsStateFormFieldKind.Count, fields[1].Kind);
    }

    [Fact]
    public void StateFile_HoldsTheSourceFigures()
    {
        UsStateRates rates = UsTestEditions.Load("2026-07").StateFor("SC", August)!;
        Assert.True(rates.HasIncomeTax);
        Assert.Equal(14000m, rates.Unemployment.WageBase);
        Assert.Equal(0.01m, rates.Unemployment.NewEmployerRate);
        Assert.Equal(20, rates.NewHire.Days);
        Assert.Empty(rates.Programs);
        Assert.False(rates.CarriedForward);
        UsStateRates next = UsTestEditions.Load("2027-01").StateFor("SC", February)!;
        Assert.False(next.CarriedForward);
        Assert.Equal(14000m, next.Unemployment.WageBase);
    }

    [Fact]
    public void ThroughTheEngine_ShowsStateAndUnemploymentCrossingTheBase()
    {
        // Biweekly 2,000, 2 allowances: 59.69 (1,551.90 / 26 = 59.688) plus 5.00 extra = 64.69.
        // Unemployment: 14,000 - 13,800 = 200 taxable x 1% = 2.00 employer. Social Security 2,000 x 6.2% = 124.00; Medicare x 1.45% = 29.00.
        UsPayrollRateTable edition = UsTestEditions.Load("2026-07");
        var engine = new UsPayrollEngine(new FakeStates(new ScWithholding()));
        var us = new UsEmployee { StateForm = Form(2) };
        us.StateForm.AdditionalWithholding = 5m;
        var ytd = new UsYearToDate { TaxableWages = new Dictionary<string, decimal> { ["sui:SC"] = 13800m } };
        var input = new UsPayInput(UsEngineTestData.Employee("SC", us: us), new UsPayAmounts(2000m, 0m, 0m, 0m, 0m, 0m), August, 26, null, edition, ytd, 5, 0m);

        UsPayResult result = engine.Calculate(input);

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:SC");
        Assert.Equal(64.69m, state.Employee);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:SC");
        Assert.Equal(200m, sui.TaxableWages);
        Assert.Equal(2.00m, sui.Employer);
        Assert.Equal(124.00m, Assert.Single(result.Taxes, t => t.Code == "social-security").Employee);
        Assert.Equal(29.00m, Assert.Single(result.Taxes, t => t.Code == "medicare").Employee);
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:"));
    }
}
