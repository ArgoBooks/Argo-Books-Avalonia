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

public class MsWithholdingTests
{
    private static readonly MsWithholding Ms = new();

    private static UsStateRates Rates(string edition) =>
        UsTestEditions.Load(edition).StateFor("MS", edition == "2026-07" ? new DateTime(2026, 7, 15) : new DateTime(2027, 1, 15))!;

    private static UsStateForm Form(string? status = null, int dependents = 0, int boxes = 0, decimal share = 0m)
    {
        var form = new UsStateForm();
        if (status != null)
        {
            form.Fields["filingStatus"] = status;
        }

        form.Fields["dependents"] = dependents.ToString();
        form.Fields["ageBlindBoxes"] = boxes.ToString();
        form.Fields["spouseShare"] = share.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return form;
    }

    private static decimal Withhold(string edition, UsStateForm form, decimal wages, int periods, decimal supplemental = 0m) =>
        Ms.Withhold(new UsStateWithholdingInput(Rates(edition), wages, supplemental, periods, new DateTime(2026, 7, 15), form,
            new UsW4(), 0m, 0m, 0m, 0m, true, "MS"));

    private static decimal W(UsStateForm form, decimal wages, int periods, decimal supplemental = 0m) =>
        Withhold("2026-07", form, wages, periods, supplemental);

    // Formula in the Department of Revenue's computer payroll flowchart (revised 8/13/25): AGP, TI = AGP - (EX + STDED),
    // TAX = 4% of TI over 10,000, PWT = TAX / periods rounded to whole dollars.

    [Fact]
    public void Single_Weekly800_FlowchartStep4b()
    {
        // AGP 41,600; TI = 41,600 - (6,000 + 2,300) = 33,300; TAX = 0.04 x 23,300 = 932; / 52 = 17.92 -> 18.
        Assert.Equal(18m, W(Form("S"), 800m, 52));
    }

    [Fact]
    public void MarriedSpouseNotEmployed_Monthly4000_Standard4600()
    {
        // AGP 48,000; TI = 48,000 - (12,000 + 4,600) = 31,400; TAX = 0.04 x 21,400 = 856; / 12 = 71.33 -> 71.
        Assert.Equal(71m, W(Form("M"), 4000m, 12));
    }

    [Fact]
    public void MarriedSpouseEmployed_Biweekly2000_Claims6500_Standard2300()
    {
        // AGP 52,000; TI = 52,000 - (6,500 + 2,300) = 43,200; TAX = 0.04 x 33,200 = 1,328; / 26 = 51.08 -> 51.
        Assert.Equal(51m, W(Form("B", share: 6500m), 2000m, 26));
    }

    [Fact]
    public void MarriedSpouseEmployed_ClaimOver12000_IsCappedAtTheJointExemption()
    {
        // Claim 13,000 counts as 12,000 (form line 2(b)); AGP 104,000; TI = 104,000 - (12,000 + 2,300) = 89,700; TAX = 0.04 x 79,700 = 3,188; / 52 = 61.31 -> 61.
        Assert.Equal(61m, W(Form("B", share: 13000m), 2000m, 52));
    }

    [Fact]
    public void HeadOfFamily_SemiMonthly2500_2Dependents_Standard3400()
    {
        // EX = 9,500 + 2 x 1,500 = 12,500; AGP 60,000; TI = 60,000 - (12,500 + 3,400) = 44,100; TAX = 0.04 x 34,100 = 1,364; / 24 = 56.83 -> 57.
        Assert.Equal(57m, W(Form("H", 2), 2500m, 24));
    }

    [Fact]
    public void Single_Weekly250_TaxableIncomeUnder10000_WithholdsNothing()
    {
        // AGP 13,000; TI = 13,000 - 8,300 = 4,700, within the 0% first 10,000 (flowchart step 4d).
        Assert.Equal(0m, W(Form("S"), 250m, 52));
    }

    [Fact]
    public void Single_Weekly100_ExemptionExceedsPay_WithholdsNothing()
    {
        // AGP 5,200 is below 6,000 + 2,300, so TI is under 0.01 (flowchart step 4a).
        Assert.Equal(0m, W(Form("S"), 100m, 52));
    }

    [Fact]
    public void Single_Monthly20000_TopOfTheRange()
    {
        // AGP 240,000; TI = 240,000 - 8,300 = 231,700; TAX = 0.04 x 221,700 = 8,868; / 12 = 739.
        Assert.Equal(739m, W(Form("S"), 20000m, 12));
    }

    [Fact]
    public void Single_Weekly1000_OneDependent_OneAgeOrBlindBox()
    {
        // EX = 6,000 + 1,500 + 1,500 = 9,000 (lines 1, 4 and 5); AGP 52,000; TI = 52,000 - (9,000 + 2,300) = 40,700; TAX = 0.04 x 30,700 = 1,228; / 52 = 23.62 -> 24.
        Assert.Equal(24m, W(Form("S", 1, 1), 1000m, 52));
    }

    [Fact]
    public void Single_Daily200_260Periods()
    {
        // AGP 52,000; TI = 52,000 - 8,300 = 43,700; TAX = 0.04 x 33,700 = 1,348; / 260 = 5.18 -> 5.
        Assert.Equal(5m, W(Form("S"), 200m, 260));
    }

    [Fact]
    public void NoCertificate_TaxesWagesWithNoExemption_BookletInstruction6()
    {
        // No exemption, standard deduction 2,300: AGP 41,600; TI = 39,300; TAX = 0.04 x 29,300 = 1,172; / 52 = 22.54 -> 23.
        Assert.Equal(23m, W(new UsStateForm(), 800m, 52));
    }

    [Fact]
    public void Rounding_HalfADollar_GoesUp()
    {
        // 1,537.50 x 12 = 18,450; TI = 18,450 - 8,300 = 10,150; TAX = 0.04 x 150 = 6; / 12 = 0.50 -> 1 (away from zero).
        Assert.Equal(1m, W(Form("S"), 1537.50m, 12));
    }

    [Fact]
    public void BonusPaidWithRegularWages_IsTaxedAsOneWeeklyPayment_BookletSection9()
    {
        // 800 + 500 = 1,300 as one payment: AGP 67,600; TI = 67,600 - 8,300 = 59,300; TAX = 0.04 x 49,300 = 1,972; / 52 = 37.92 -> 38.
        Assert.Equal(38m, W(Form("S"), 800m, 52, 500m));
    }

    [Fact]
    public void Y2027_TheRateFallsTo3Point75Percent()
    {
        // HB 1 (2025): 3.75% for 2027. AGP 41,600; TI = 41,600 - 8,300 = 33,300; TAX = 0.0375 x 23,300 = 873.75; / 52 = 16.80 -> 17.
        Assert.Equal(17m, Withhold("2027-01", Form("S"), 800m, 52));

        // Biweekly 2,000: AGP 52,000; TI = 43,700; TAX = 0.0375 x 33,700 = 1,263.75; / 26 = 48.61 -> 49.
        Assert.Equal(49m, Withhold("2027-01", Form("S"), 2000m, 26));
    }

    // Files and certificate.

    [Fact]
    public void FormFields_AreTheForm89350Boxes()
    {
        Assert.True(Ms.IsImplemented);
        Assert.Equal(["filingStatus", "spouseShare", "dependents", "ageBlindBoxes"], Ms.FormFields.Select(f => f.Key));
        Assert.Equal(["0", "S", "M", "B", "H"], Ms.FormFields[0].Options!.Select(o => o.Key));
        Assert.Equal(UsStateFormFieldKind.Money, Ms.FormFields[1].Kind);
        Assert.Equal(UsStateFormFieldKind.Count, Ms.FormFields[2].Kind);
        Assert.Equal(UsStateFormFieldKind.Count, Ms.FormFields[3].Kind);
    }

    [Fact]
    public void StateFile_2026_HoldsTheSourcesFigures()
    {
        UsStateRates r = Rates("2026-07");
        Assert.True(r.HasIncomeTax);
        Assert.False(r.CarriedForward);
        Assert.Equal(15, r.NewHire.Days);
        Assert.Equal(14000m, r.Unemployment.WageBase);
        Assert.Equal(0.01m, r.Unemployment.NewEmployerRate);
        Assert.Empty(r.Programs);
        Assert.Empty(r.Reciprocity);
        Assert.False(r.ResidentCredit);
        Assert.Equal("state:MS", r.WithholdingAgency.Id);
    }

    [Fact]
    public void StateFile_2027_IsCarriedForward()
    {
        UsStateRates r = Rates("2027-01");
        Assert.True(r.CarriedForward);
        Assert.Equal(0.0375m, r.Withholding.GetProperty("rate").GetDecimal());
        Assert.Equal(14000m, r.Unemployment.WageBase);
    }

    [Fact]
    public void Engine_MississippiPay_ShowsStateUnemploymentCrossingTheWageBase_AndNoProgramLine()
    {
        // Biweekly single 3,000, federal exempt: AGP 78,000; TI = 78,000 - 8,300 = 69,700; TAX = 0.04 x 59,700 = 2,388; / 26 = 91.85 -> 92.
        // Unemployment: 14,000 - 13,000 earlier = 1,000 taxable x 1.00% = 10.00, employer only.
        var us = new UsEmployee { W4 = new UsW4 { Exempt = true }, StateForm = Form("S") };
        Employee employee = UsEngineTestData.Employee("MS", us: us);
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:MS", TaxableWages = 13000m, Withheld = 0m }],
        };
        var data = new CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, UsEngineTestData.PayDate, null);

        UsPayResult result = new UsPayrollEngine().Calculate(
            UsEngineTestData.Input(employee, UsTestEditions.Load(), 3000m, yearToDate: ytd));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:MS");
        Assert.Equal(92m, state.Employee);
        Assert.Equal(3000m, state.TaxableWages);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:MS");
        Assert.Equal(1000m, sui.TaxableWages);
        Assert.Equal(10.00m, sui.Employer);
        Assert.Equal(0m, sui.Employee);
        Assert.Equal(186.00m, Assert.Single(result.Taxes, t => t.Code == "social-security").Employee);
        Assert.Equal(43.50m, Assert.Single(result.Taxes, t => t.Code == "medicare").Employee);
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:MS"));
    }
}
