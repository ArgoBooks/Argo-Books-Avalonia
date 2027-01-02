using Xunit;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

public class AlWithholdingTests
{
    private static readonly AlWithholding Al = new();

    private static UsStateRates Rates(string edition) =>
        UsTestEditions.Load(edition).StateFor("AL", edition == "2026-07" ? new DateTime(2026, 7, 15) : new DateTime(2027, 1, 15))!;

    private static UsStateForm Form(string? status = null, int dependents = 0)
    {
        var form = new UsStateForm();
        if (status != null)
        {
            form.Fields["filingStatus"] = status;
        }

        if (dependents > 0)
        {
            form.Fields["dependents"] = dependents.ToString();
        }

        return form;
    }

    private static decimal Withhold(string edition, UsStateForm form, decimal wages, int periods, decimal federal, decimal supplemental = 0m) =>
        Al.Withhold(new UsStateWithholdingInput(Rates(edition), wages, supplemental, periods, new DateTime(2026, 7, 15), form,
            new UsW4(), federal, federal, 0m, 0m, true, "AL"));

    private static decimal W(UsStateForm form, decimal wages, int periods, decimal federal = 0m, decimal supplemental = 0m) =>
        Withhold("2026-07", form, wages, periods, federal, supplemental);

    // Booklet page 7 formula and its worked example.

    [Fact]
    public void BonusPay_DeductsTheFederalTaxOnTheRegularWagesOnly_BookletPage7Step3()
    {
        // The federal tax is 50.00 on the 1,000 regular wages plus 22% x 2,000 = 440.00 on the bonus, 490.00 in all.
        // Regular part is the Single_Biweekly_1000_FedOf50 case, 37.36 (federal 50 x 26 = 1,300); bonus 2,000 x 5% = 100.00 (booklet page 3).
        decimal tax = Al.Withhold(new UsStateWithholdingInput(Rates("2026-07"), 1000m, 2000m, 26, new DateTime(2026, 7, 15), Form("S"),
            new UsW4(), 490m, 50m, 0m, 0m, true, "AL"));

        Assert.Equal(137.36m, tax);
    }

    [Fact]
    public void GuideExample_M2_Weekly850_FederalOf35_19()
    {
        // 850 x 52 = 44,200; std 5,000; fed 35.19 x 52 = 1,829.88 (guide shows 1,830); exemption 3,000; 2 x 1,000; taxable 32,370.12.
        // 1,000 x 2% = 20; 5,000 x 4% = 200; 26,370.12 x 5% = 1,318.506; 1,538.506 / 52 = 29.5867 -> 29.59 (guide: 29.59).
        Assert.Equal(29.59m, W(Form("M", 2), 850m, 52, 35.19m));
    }

    [Fact]
    public void Single_Biweekly_1000_FedOf50_StandardDeductionStep()
    {
        // GI 26,000 is 1 increment above 25,999: std 3,000 - 25 = 2,975; fed 50 x 26 = 1,300; S 1,500; taxable 20,225.
        // 10 + 100 + (20,225 - 3,000) x 5% = 861.25 -> 971.25; / 26 = 37.3558 -> 37.36.
        Assert.Equal(37.36m, W(Form("S"), 1000m, 26, 50m));
    }

    [Fact]
    public void ZeroExemption_Monthly5000_NoPersonalExemption_StandardDeduction2500()
    {
        // GI 60,000 >= 35,500: std 2,500; fed 400 x 12 = 4,800; "0" exemption 0; taxable 52,700.
        // 10 + 100 + 49,700 x 5% = 2,485 -> 2,595; / 12 = 216.25.
        Assert.Equal(216.25m, W(Form("0"), 5000m, 12, 400m));
    }

    [Fact]
    public void NoCertificate_UsesZeroExemptions()
    {
        // Same as the "0" case: the booklet says to withhold at zero exemptions when no A-4 is filed.
        Assert.Equal(216.25m, W(Form(), 5000m, 12, 400m));
    }

    [Fact]
    public void MarriedSeparate_SemiMonthly600_StandardDeductionSchedule()
    {
        // GI 14,400: 1,401 above 12,999 = 6 increments of 250: std 4,250 - 6 x 88 = 3,722 (schedule row 14,250-14,499: 3,722).
        // fed 20 x 24 = 480; MS 1,500; taxable 14,400 - 5,702 = 8,698; 10 + 100 + 5,698 x 5% = 284.90 -> 394.90; / 24 = 16.4542 -> 16.45.
        Assert.Equal(16.45m, W(Form("MS"), 600m, 24, 20m));
    }

    [Fact]
    public void HeadOfFamily_Weekly700_3Dependents_TopStandardDeductionFloor()
    {
        // GI 36,400 >= 35,500: std 2,500; fed 30 x 52 = 1,560; H 3,000; 3 x 1,000 = 3,000; taxable 36,400 - 10,060 = 26,340.
        // 10 + 100 + 23,340 x 5% = 1,167 -> 1,277; / 52 = 24.5577 -> 24.56.
        Assert.Equal(24.56m, W(Form("H", 3), 700m, 52, 30m));
    }

    [Fact]
    public void Married_Monthly12000_2Dependents_TopBracketAndDependentsOver100k()
    {
        // GI 144,000 > 100,000: dependents 2 x 300 = 600; std 5,000; fed 1,500 x 12 = 18,000; M 3,000; taxable 144,000 - 26,600 = 117,400.
        // M brackets: 20 + 200 + 111,400 x 5% = 5,570 -> 5,790; / 12 = 482.50.
        Assert.Equal(482.50m, W(Form("M", 2), 12000m, 12, 1500m));
    }

    [Fact]
    public void Single_Weekly1500_1Dependent_DependentsBetween50kAnd100k()
    {
        // GI 78,000: dependent 1 x 500; std 2,500; fed 200 x 52 = 10,400; S 1,500; taxable 78,000 - 14,900 = 63,100.
        // 10 + 100 + 60,100 x 5% = 3,005 -> 3,115; / 52 = 59.9038 -> 59.90.
        Assert.Equal(59.90m, W(Form("S", 1), 1500m, 52, 200m));
    }

    [Fact]
    public void Single_Weekly40_DeductionsExceedWages_WithholdsNothing()
    {
        // GI 2,080 is below std 3,000 + S 1,500, so the taxable amount is below zero.
        Assert.Equal(0m, W(Form("S"), 40m, 52));
    }

    [Fact]
    public void Single_Biweekly_Bonus2000_TakenAtFivePercent()
    {
        // Regular: GI 26,000; std 2,975; S 1,500; taxable 21,525; 110 + 18,525 x 5% = 926.25 -> 1,036.25; / 26 = 39.8558 -> 39.86.
        // Bonus: 2,000 x 5% = 100.00 (booklet page 3). Total 139.86.
        Assert.Equal(139.86m, W(Form("S"), 1000m, 26, 0m, 2000m));
    }

    [Fact]
    public void Single_GrossIncomeOf25999_StillTakesFullDeduction3000()
    {
        // std 3,000; S 1,500; taxable 21,499; 110 + 18,499 x 5% = 924.95 -> 1,034.95 (one period).
        Assert.Equal(1034.95m, W(Form("S"), 25999m, 1));
    }

    [Fact]
    public void Single_GrossIncomeOf35499_Takes2525_AndOf35500_Takes2500()
    {
        // 35,499: 9,500 / 500 = 19 increments: 3,000 - 475 = 2,525 (schedule row 35,000-35,499). taxable 31,474; 110 + 28,474 x 5% = 1,533.70.
        Assert.Equal(1533.70m, W(Form("S"), 35499m, 1));

        // 35,500: std 2,500; taxable 31,500; 110 + 28,500 x 5% = 1,535.00.
        Assert.Equal(1535.00m, W(Form("S"), 35500m, 1));
    }

    [Fact]
    public void Married_GrossIncomeOf30000_Takes6925_FromTheSchedule()
    {
        // 4,001 above 25,999 = 9 increments of 500: 8,500 - 9 x 175 = 6,925 (schedule row 30,000-30,499). M 3,000; taxable 20,075.
        // 20 + 200 + 14,075 x 5% = 703.75 -> 923.75 (one period).
        Assert.Equal(923.75m, W(Form("M"), 30000m, 1));
    }

    [Fact]
    public void Y2027_CarriedForward_SameRules()
    {
        Assert.Equal(29.59m, Withhold("2027-01", Form("M", 2), 850m, 52, 35.19m));
    }

    // Files and certificate.

    [Fact]
    public void FormFields_AreTheA4Boxes()
    {
        Assert.True(Al.IsImplemented);
        Assert.Equal(["filingStatus", "dependents"], Al.FormFields.Select(f => f.Key));
        UsStateFormField status = Al.FormFields[0];
        Assert.Equal(UsStateFormFieldKind.Choice, status.Kind);
        Assert.Equal(["0", "S", "MS", "M", "H"], status.Options!.Select(o => o.Key));
        Assert.Equal(UsStateFormFieldKind.Count, Al.FormFields[1].Kind);
    }

    [Fact]
    public void StateFile_2026_HoldsTheGuidesFigures()
    {
        UsStateRates r = Rates("2026-07");
        Assert.True(r.HasIncomeTax);
        Assert.False(r.CarriedForward);
        Assert.Equal(20, r.NewHire.Days);
        Assert.Equal(8000m, r.Unemployment.WageBase);
        Assert.Equal(0.027m, r.Unemployment.NewEmployerRate);
        Assert.Empty(r.Programs);
        Assert.Empty(r.Reciprocity);
        Assert.False(r.ResidentCredit);
        Assert.Equal("state:AL", r.WithholdingAgency.Id);
    }

    [Fact]
    public void StateFile_2027_IsCarriedForward()
    {
        UsStateRates r = Rates("2027-01");
        Assert.True(r.CarriedForward);
        Assert.Equal(8000m, r.Unemployment.WageBase);
    }

    [Fact]
    public void Engine_AlabamaPay_ShowsStateUnemploymentCrossingTheWageBase_AndNoProgramLine()
    {
        // Biweekly single 3,000, federal exempt so federal tax is 0: GI 78,000; std 2,500; S 1,500; taxable 74,000.
        // 110 + 71,000 x 5% = 3,550 -> 3,660; / 26 = 140.7692 -> 140.77.
        // Unemployment: 8,000 - 7,000 earlier = 1,000 taxable x 2.70% = 27.00, employer only.
        var us = new UsEmployee { W4 = new UsW4 { Exempt = true }, StateForm = Form("S") };
        Employee employee = UsEngineTestData.Employee("AL", us: us);
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:AL", TaxableWages = 7000m, Withheld = 0m }],
        };
        var data = new CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, UsEngineTestData.PayDate, null);

        UsPayResult result = new UsPayrollEngine().Calculate(
            UsEngineTestData.Input(employee, UsTestEditions.Load(), 3000m, yearToDate: ytd));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:AL");
        Assert.Equal(140.77m, state.Employee);
        Assert.Equal(3000m, state.TaxableWages);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:AL");
        Assert.Equal(1000m, sui.TaxableWages);
        Assert.Equal(27.00m, sui.Employer);
        Assert.Equal(0m, sui.Employee);
        Assert.Equal(186.00m, Assert.Single(result.Taxes, t => t.Code == "social-security").Employee);
        Assert.Equal(43.50m, Assert.Single(result.Taxes, t => t.Code == "medicare").Employee);
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:AL"));
    }
}
