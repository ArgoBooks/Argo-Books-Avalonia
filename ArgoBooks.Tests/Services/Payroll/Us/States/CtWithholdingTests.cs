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

public class CtWithholdingTests
{
    private static readonly CtWithholding Ct = new();

    private static UsStateRates Rates(string edition) =>
        UsTestEditions.Load(edition).StateFor("CT", edition == "2026-07" ? new DateTime(2026, 7, 15) : new DateTime(2027, 1, 15))!;

    private static UsStateForm Form(string? code, string? reduced = null, bool msrra = false)
    {
        var form = new UsStateForm();
        if (code != null)
        {
            form.Fields["code"] = code;
        }

        if (reduced != null)
        {
            form.Fields["reducedWithholding"] = reduced;
        }

        if (msrra)
        {
            form.Fields["msrra"] = "true";
        }

        return form;
    }

    private static decimal Withhold(string edition, UsStateForm form, decimal wages, int periods, decimal supplemental = 0m) =>
        Ct.Withhold(new UsStateWithholdingInput(Rates(edition), wages, supplemental, periods, new DateTime(2026, 7, 15), form,
            new UsW4(), 0m, 0m, 0m, 0m, true, "CT"));

    private static decimal W26(string? code, decimal wages, int periods, decimal supplemental = 0m) =>
        Withhold("2026-07", Form(code), wages, periods, supplemental);

    private static decimal W27(string? code, decimal wages, int periods) =>
        Withhold("2027-01", Form(code), wages, periods);

    // The guide's published examples read the withholding tables, which are worked at each wage band's midpoint (TPG-211 steps 1 to 16).

    [Fact]
    public void Example9_TableRow_990To1000Weekly_CodeA_Is39_97()
    {
        // Circular CT Example 9 and the weekly table row $990-$1,000 for code A: $39.97; the band midpoint is $995.
        Assert.Equal(39.97m, W26("A", 995m, 52));
        Assert.Equal(39.97m, W27("A", 995m, 52));
    }

    [Fact]
    public void Example8_TableRow_692To701Weekly_CodeF_Is17_65()
    {
        // Circular CT Example 8 ($17.65 for code F at $700 weekly); the row is $692-$701, midpoint $696.50.
        Assert.Equal(17.65m, W26("F", 696.50m, 52));
    }

    [Fact]
    public void Example10_TableRow_2269To2307Biweekly_CodeB_Is78_82()
    {
        // Circular CT Example 10 ($78.82 for code B at $2,300 biweekly); the 2027 biweekly row is $2,269-$2,307, midpoint $2,288.
        Assert.Equal(78.82m, W26("B", 2288m, 26));
        Assert.Equal(78.82m, W27("B", 2288m, 26));
    }

    [Fact]
    public void TableRow_Weekly0To19_CodeD_Is0_19()
    {
        // 2027 weekly table row $0-$19, code D: 9.50 x 52 = 494 x 2% = 9.88; / 52 = 0.19.
        Assert.Equal(0.19m, W27("D", 9.5m, 52));
    }

    // Hand cases from TPG-211 Tables A to E.

    [Fact]
    public void CodeC_Monthly4000_Table_A_B_E()
    {
        // 48,000: Table A code C 24,000 -> 24,000 taxable; Table B code C 400 + 4.5% x 4,000 = 580; C and D add nothing; Table E .15 -> 493.00; / 12 = 41.0833.
        Assert.Equal(41.08m, W26("C", 4000m, 12));
    }

    [Fact]
    public void CodeB_SemiMonthly3000_Table_B_E()
    {
        // 72,000: Table A code B 0; Table B code B 320 + 4.5% x 56,000 = 2,840; Table C 0 (to 78,500); Table E .10 -> 2,556.00; / 24 = 106.50.
        Assert.Equal(106.50m, W26("B", 3000m, 24));
    }

    [Fact]
    public void CodeA_Biweekly20000_TopBracket_C_D()
    {
        // 520,000: Table B 31,250 + 6.99% x 20,000 = 32,648; Table C 250; Table D (515,000-520,000) 3,150; Table E 0 -> 36,048; / 26 = 1,386.4615.
        Assert.Equal(1386.46m, W26("A", 20000m, 26));
    }

    [Fact]
    public void CodeF_Weekly250_IncomeUnderExemption_WithholdsNothing()
    {
        // 13,000 less the code F exemption of 15,000 is below zero, so step 6 stops at zero.
        Assert.Equal(0m, W26("F", 250m, 52));
    }

    [Fact]
    public void CodeD_Weekly1000_NoExemptionNoCredit()
    {
        // 52,000: Table B 2,000 + 5.5% x 2,000 = 2,110; Table C 25 (50,250-52,750); credit 0 -> 2,135; / 52 = 41.0577.
        Assert.Equal(41.06m, W26("D", 1000m, 52));
    }

    [Fact]
    public void CodeE_WithholdsNothing()
    {
        Assert.Equal(0m, W26("E", 5000m, 26));
    }

    [Fact]
    public void NoCertificate_WithholdsFlat6_99Percent()
    {
        // Circular CT: no completed CT-W4 means a flat 6.99% with no exemption. 2,000 x 6.99% = 139.80.
        Assert.Equal(139.80m, W26(null, 2000m, 26));
        Assert.Equal(139.80m, W26("none", 2000m, 26));
    }

    [Fact]
    public void CodeA_Weekly500_ExemptionAndCredit()
    {
        // 26,000: Table A code A (25,000-26,000) 10,000 -> 16,000 taxable; Table B 200 + 4.5% x 6,000 = 470; Table E (25,500-26,000) .13 -> 408.90; / 52 = 7.8635.
        Assert.Equal(7.86m, W26("A", 500m, 52));
    }

    [Fact]
    public void CodeF_Biweekly1800_CreditOnly()
    {
        // 46,800: exemption 0 (44,000 and up); Table B 200 + 4.5% x 36,800 = 1,856; Table E code F (33,300-60,000) .10 -> 1,670.40; / 26 = 64.2462.
        Assert.Equal(64.25m, W26("F", 1800m, 26));
    }

    [Fact]
    public void CodeA_Biweekly2000_ReducedWithholdingLine3_IsSubtracted()
    {
        // 52,000: 2,110 + 25 = 2,135 x .98 = 2,092.30; / 26 = 80.4731 -> 80.47; step 15 subtracts line 3 of 20 -> 60.47.
        Assert.Equal(80.47m, Withhold("2026-07", Form("A"), 2000m, 26));
        Assert.Equal(60.47m, Withhold("2026-07", Form("A", reduced: "20"), 2000m, 26));
    }

    [Fact]
    public void ReducedWithholding_LargerThanTheTax_FloorsAtZero()
    {
        Assert.Equal(0m, Withhold("2026-07", Form("A", reduced: "500"), 2000m, 26));
    }

    [Fact]
    public void Supplemental_PaidAlone_WithNoEarlierRegularPay_IsWithheldAtTheFlatTopRate()
    {
        // Hand case: a 5,000 bonus with no regular wages to add it to is 5,000 x 6.99% = 349.50, not annualized to 130,000.
        Assert.Equal(349.50m, W26("A", 0m, 26, supplemental: 5000m));
        Assert.Equal(349.50m, W26("F", 0m, 26, supplemental: 5000m));
        Assert.Equal(349.50m, W26(null, 0m, 26, supplemental: 5000m));
    }

    private static decimal BonusAlone(string code, decimal earlierRegularWages, decimal bonus) =>
        Ct.Withhold(new UsStateWithholdingInput(Rates("2026-07"), 0m, bonus, 26, new DateTime(2026, 7, 15), Form(code),
            new UsW4(), 0m, 0m, 0m, 0m, true, "CT", EarlierRegularWages: earlierRegularWages));

    [Fact]
    public void Supplemental_PaidAlone_IsAddedToTheEarlierRegularPay_CircularCtDifferentTime()
    {
        // Code F biweekly, 2,000 regular: 52,000 has no exemption, 2,000 + 2,000 x 5.5% = 2,110, less the 10% credit = 1,899; / 26 = 73.04.
        // With a 5,000 bonus, 182,000: 4,750 + 82,000 x 6% = 9,670, add-back 250, recapture 250, no credit = 10,170; / 26 = 391.15; 391.15 - 73.04 = 318.11.
        Assert.Equal(318.11m, BonusAlone("F", 2000m, 5000m));

        // With a 500 bonus, 65,000: 2,000 + 15,000 x 5.5% = 2,825, add-back 50, no credit = 2,875; / 26 = 110.58; 110.58 - 73.04 = 37.54.
        Assert.Equal(37.54m, BonusAlone("F", 2000m, 500m));
    }

    [Fact]
    public void Supplemental_PaidAlone_CodeE_IsZero()
    {
        Assert.Equal(0m, W26("E", 0m, 26, supplemental: 5000m));
    }

    [Fact]
    public void Supplemental_PaidWithRegularWages_IsTaxedAsOnePayment()
    {
        // Circular CT Example 11: weekly 1,000 + 500 bonus = 1,500 x 52 = 78,000; Table B 2,000 + 5.5% x 28,000 = 3,540; Table C 250; credit 0 -> 3,790; / 52 = 72.8846.
        Assert.Equal(72.88m, W26("A", 1000m, 52, supplemental: 500m));
    }

    [Fact]
    public void MsrraBox_WithholdsNothing()
    {
        Assert.Equal(0m, Withhold("2026-07", Form("A", msrra: true), 2000m, 26));
    }

    [Fact]
    public void FormFields_AreTheCertificatesLines()
    {
        Assert.Equal(["code", "reducedWithholding", "msrra"], Ct.FormFields.Select(f => f.Key).ToArray());
        Assert.Equal(["none", "A", "B", "C", "D", "E", "F"], Ct.FormFields[0].Options!.Select(o => o.Key).ToArray());
        Assert.True(Ct.IsImplemented);
    }

    [Fact]
    public void Edition2026_Facts()
    {
        UsStateRates r = Rates("2026-07");
        Assert.Equal(27000m, r.Unemployment.WageBase);
        Assert.Equal(0.019m, r.Unemployment.NewEmployerRate);
        Assert.Equal(20, r.NewHire.Days);
        UsProgramRates leave = Assert.Single(r.Programs);
        Assert.Equal(0.005m, leave.EmployeeRate);
        Assert.Equal(0m, leave.EmployerRate);
        Assert.Equal(184500m, leave.WageBase);
        Assert.True(r.ResidentCredit);
    }

    [Fact]
    public void Edition2027_Facts()
    {
        UsStateRates r = Rates("2027-01");
        Assert.False(r.CarriedForward);
        Assert.Equal(27900m, r.Unemployment.WageBase);
        Assert.Equal(14, r.NewHire.Days);
        Assert.Equal(192300m, Assert.Single(r.Programs).WageBase);
    }

    [Fact]
    public void Engine_ConnecticutPay_ShowsStateUnemploymentCrossingTheWageBase_AndPaidLeave()
    {
        // Biweekly code F 3,000: 78,000; Table B 2,000 + 5.5% x 28,000 = 3,540; Table C (76,500-81,500) 125; credit 0 -> 3,665; / 26 = 140.9615.
        // Unemployment: 27,000 - 26,000 earlier = 1,000 taxable x 1.9% = 19.00, employer only. Paid Leave: 3,000 x 0.5% = 15.00, employee only.
        Employee employee = UsEngineTestData.Employee("CT");
        employee.Us!.StateForm = Form("F");
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:CT", TaxableWages = 26000m, Withheld = 0m }],
        };
        var data = new CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, UsEngineTestData.PayDate, null);

        UsPayResult result = new UsPayrollEngine().Calculate(
            UsEngineTestData.Input(employee, UsTestEditions.Load(), 3000m, yearToDate: ytd, employeeCount: 12));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:CT");
        Assert.Equal(140.96m, state.Employee);
        Assert.Equal(3000m, state.TaxableWages);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:CT");
        Assert.Equal(1000m, sui.TaxableWages);
        Assert.Equal(19.00m, sui.Employer);
        Assert.Equal(0m, sui.Employee);
        UsTaxLine leave = Assert.Single(result.Taxes, t => t.Code == "program:CT:paid-leave");
        Assert.Equal(15.00m, leave.Employee);
        Assert.Equal(0m, leave.Employer);
        Assert.Equal(3000m, leave.TaxableWages);
    }
}
