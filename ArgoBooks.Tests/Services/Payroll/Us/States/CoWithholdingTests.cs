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

public class CoWithholdingTests
{
    private static readonly CoWithholding Co = new();

    private static UsStateRates Rates(string edition) =>
        UsTestEditions.Load(edition).StateFor("CO", edition == "2026-07" ? new DateTime(2026, 7, 15) : new DateTime(2027, 1, 15))!;

    private static UsStateForm Form(string? allowance = null, string? credit = null)
    {
        var form = new UsStateForm();
        if (allowance != null)
        {
            form.Fields["allowance"] = allowance;
        }

        if (credit != null)
        {
            form.Fields["creditAllowance"] = credit;
        }

        return form;
    }

    private static UsW4 W4(UsFilingStatus status = UsFilingStatus.SingleOrMarriedSeparately, bool exempt = false) =>
        new() { FilingStatus = status, Exempt = exempt };

    private static decimal Withhold(string edition, UsStateForm form, decimal wages, int periods, UsW4? w4 = null, decimal supplemental = 0m) =>
        Co.Withhold(new UsStateWithholdingInput(Rates(edition), wages, supplemental, periods, new DateTime(2026, 7, 15), form,
            w4 ?? W4(), 0m, 0m, 0m, 0m, true, "CO"));

    private static decimal W26(UsStateForm form, decimal wages, int periods, UsW4? w4 = null, decimal supplemental = 0m) =>
        Withhold("2026-07", form, wages, periods, w4, supplemental);

    private static decimal W27(UsStateForm form, decimal wages, int periods, UsW4? w4 = null, decimal supplemental = 0m) =>
        Withhold("2027-01", form, wages, periods, w4, supplemental);

    // 2026: DR 1098 steps 1 and 2: wages x periods, less the allowance, x 4.40%, / periods.

    [Fact]
    public void Y2026_Single_Biweekly_W4Only_DefaultAllowance5500()
    {
        // 2,000 x 26 = 52,000 - 5,500 = 46,500 x 0.044 = 2,046.00; / 26 = 78.6923 -> 78.69.
        Assert.Equal(78.69m, W26(Form(), 2000m, 26));
    }

    [Fact]
    public void Y2026_MarriedJointly_Weekly_W4Only_DefaultAllowance11000()
    {
        // 1,500 x 52 = 78,000 - 11,000 = 67,000 x 0.044 = 2,948.00; / 52 = 56.6923 -> 56.69.
        Assert.Equal(56.69m, W26(Form(), 1500m, 52, W4(UsFilingStatus.MarriedJointly)));
    }

    [Fact]
    public void Y2026_HeadOfHousehold_Monthly_W4Only_UsesTheOtherwise5500()
    {
        // 4,000 x 12 = 48,000 - 5,500 = 42,500 x 0.044 = 1,870.00; / 12 = 155.8333 -> 155.83.
        Assert.Equal(155.83m, W26(Form(), 4000m, 12, W4(UsFilingStatus.HeadOfHousehold)));
    }

    [Fact]
    public void Y2026_Dr0004Line2_Semimonthly()
    {
        // 2,500 x 24 = 60,000 - 14,000 (DR 0004 line 2) = 46,000 x 0.044 = 2,024.00; / 24 = 84.3333 -> 84.33.
        Assert.Equal(84.33m, W26(Form("14000"), 2500m, 24));
    }

    [Fact]
    public void Y2026_Dr0004Line2OfZero_IsUsedAsEntered_NotTheW4Amount()
    {
        // Worksheet rule 1: an amount of zero counts. 100 x 52 = 5,200 x 0.044 = 228.80; / 52 = 4.40.
        Assert.Equal(4.40m, W26(Form("0"), 100m, 52));
    }

    [Fact]
    public void Y2026_WageBelowTheAllowance_WithholdsNothing()
    {
        // 100 x 52 = 5,200 - 5,500 is below zero, so line 2b is zero.
        Assert.Equal(0m, W26(Form(), 100m, 52));
    }

    [Fact]
    public void Y2026_TopWage_Monthly_Flat440()
    {
        // 1,000,000 x 12 = 12,000,000 - 5,500 = 11,994,500 x 0.044 = 527,758.00; / 12 = 43,979.8333 -> 43,979.83.
        Assert.Equal(43979.83m, W26(Form(), 1000000m, 12));
    }

    [Fact]
    public void Y2026_RegularPlusSupplemental_AreOnePeriodsWages()
    {
        // (2,000 + 500) x 26 = 65,000 - 5,500 = 59,500 x 0.044 = 2,618.00; / 26 = 100.6923 -> 100.69.
        Assert.Equal(100.69m, W26(Form(), 2000m, 26, supplemental: 500m));
    }

    [Fact]
    public void Y2026_LargeAllowance_BiweeklyLowersTheTax()
    {
        // 3,000 x 26 = 78,000 - 30,000 = 48,000 x 0.044 = 2,112.00; / 26 = 81.2308 -> 81.23.
        Assert.Equal(81.23m, W26(Form("30000"), 3000m, 26));
    }

    [Fact]
    public void Y2026_Daily_260Periods()
    {
        // 300 x 260 = 78,000 - 5,500 = 72,500 x 0.044 = 3,190.00; / 260 = 12.2692 -> 12.27.
        Assert.Equal(12.27m, W26(Form(), 300m, 260));
    }

    [Fact]
    public void Y2026_Annual_MarriedJointly()
    {
        // 60,000 - 11,000 = 49,000 x 0.044 = 2,156.00; / 1.
        Assert.Equal(2156.00m, W26(Form(), 60000m, 1, W4(UsFilingStatus.MarriedJointly)));
    }

    [Fact]
    public void Y2026_Quarterly_4Periods()
    {
        // 15,000 x 4 = 60,000 - 5,500 = 54,500 x 0.044 = 2,398.00; / 4 = 599.50.
        Assert.Equal(599.50m, W26(Form(), 15000m, 4));
    }

    [Fact]
    public void Y2026_ExemptW4WithNoDr0004_WithholdsNothing()
    {
        // Worksheet rule 3: a W-4 that claims exempt, with no DR 0004, uses a withholding amount of zero.
        Assert.Equal(0m, W26(Form(), 2000m, 26, W4(exempt: true)));
    }

    [Fact]
    public void Y2026_ExemptW4WithDr0004_UsesTheDr0004()
    {
        // Worksheet rule 1: a DR 0004 wins. 2,000 x 26 = 52,000 - 14,000 = 38,000 x 0.044 = 1,672.00; / 26 = 64.3077 -> 64.31.
        Assert.Equal(64.31m, W26(Form("14000"), 2000m, 26, W4(exempt: true)));
    }

    [Fact]
    public void Y2026_TaxCreditBox_IsIgnored_BecauseTheCertificateHasNoLine3Credit()
    {
        Assert.Equal(78.69m, W26(Form(credit: "500"), 2000m, 26));
    }

    // 2027: DR 1098 steps 1 to 3 and the Withholding Table.

    [Fact]
    public void Y2027_Bracket1_Single_Biweekly()
    {
        // 800 x 26 = 20,800 - 5,500 = 15,300 x 0.037 = 566.10; / 26 = 21.7731 -> 21.77.
        Assert.Equal(21.77m, W27(Form(), 800m, 26));
    }

    [Fact]
    public void Y2027_Bracket2_Single_Weekly()
    {
        // 1,000 x 52 = 52,000 - 5,500 = 46,500; row 2: 925 + (46,500 - 25,001) x 0.042 = 925 + 902.958 = 1,827.958; / 52 = 35.1530 -> 35.15.
        Assert.Equal(35.15m, W27(Form(), 1000m, 52));
    }

    [Fact]
    public void Y2027_Bracket3_MarriedJointly_Monthly()
    {
        // 12,000 x 12 = 144,000 - 11,000 = 133,000; row 3: 4,075 + (133,000 - 100,001) x 0.044 = 4,075 + 1,451.956 = 5,526.956; / 12 = 460.5797 -> 460.58.
        Assert.Equal(460.58m, W27(Form(), 12000m, 12, W4(UsFilingStatus.MarriedJointly)));
    }

    [Fact]
    public void Y2027_Bracket4_Single_Annual()
    {
        // 600,000 - 5,500 = 594,500; row 4: 21,675 + (594,500 - 500,001) x 0.074 = 21,675 + 6,992.926 = 28,667.926 -> 28,667.93.
        Assert.Equal(28667.93m, W27(Form(), 600000m, 1));
    }

    [Fact]
    public void Y2027_Bracket5_HeadOfHousehold_Annual_DefaultAllowance8500()
    {
        // 800,000 - 8,500 = 791,500; row 5: 40,175 + (791,500 - 750,001) x 0.079 = 40,175 + 3,278.421 = 43,453.421 -> 43,453.42.
        Assert.Equal(43453.42m, W27(Form(), 800000m, 1, W4(UsFilingStatus.HeadOfHousehold)));
    }

    [Fact]
    public void Y2027_TopBracket6_Single_Annual()
    {
        // 1,500,000 - 5,500 = 1,494,500; row 6: 59,925 + (1,494,500 - 1,000,001) x 0.084 = 59,925 + 41,537.916 = 101,462.916 -> 101,462.92.
        Assert.Equal(101462.92m, W27(Form(), 1500000m, 1));
    }

    [Fact]
    public void Y2027_AdjustedWagesExactly25000_StaysInRow1()
    {
        // 30,500 - 5,500 = 25,000; row 1: 25,000 x 0.037 = 925.00.
        Assert.Equal(925.00m, W27(Form(), 30500m, 1));
    }

    [Fact]
    public void Y2027_AdjustedWagesExactly100000_StaysInRow2()
    {
        // 105,500 - 5,500 = 100,000; row 2: 925 + (100,000 - 25,001) x 0.042 = 925 + 3,149.958 = 4,074.958 -> 4,074.96.
        Assert.Equal(4074.96m, W27(Form(), 105500m, 1));
    }

    [Fact]
    public void Y2027_TaxCreditAllowance_Line3a_ComesOffTheAnnualTax()
    {
        // Tentative 1,827.958 (46,500 adjusted) - 300 credit = 1,527.958; / 26 = 58.7676 -> 58.77.
        Assert.Equal(58.77m, W27(Form(credit: "300"), 2000m, 26));
    }

    [Fact]
    public void Y2027_CreditLargerThanTheTax_WithholdsNothing()
    {
        // Line 3b: 1,827.958 - 5,000 is below zero, so zero.
        Assert.Equal(0m, W27(Form(credit: "5000"), 2000m, 26));
    }

    [Fact]
    public void Y2027_Dr0004Line2_Table1A_Single_OneJob()
    {
        // 2,000 x 26 = 52,000 - 14,500 = 37,500; row 2: 925 + (37,500 - 25,001) x 0.042 = 925 + 524.958 = 1,449.958; / 26 = 55.7676 -> 55.77.
        Assert.Equal(55.77m, W27(Form("14500"), 2000m, 26));
    }

    [Fact]
    public void Y2027_WageBelowTheAllowance_WithholdsNothing()
    {
        Assert.Equal(0m, W27(Form(), 100m, 52));
    }

    [Fact]
    public void Y2027_RegularPlusSupplemental_Weekly()
    {
        // (1,000 + 500) x 52 = 78,000 - 5,500 = 72,500; row 2: 925 + (72,500 - 25,001) x 0.042 = 925 + 1,994.958 = 2,919.958; / 52 = 56.1530 -> 56.15.
        Assert.Equal(56.15m, W27(Form(), 1000m, 52, supplemental: 500m));
    }

    [Fact]
    public void Y2027_ExemptW4WithNoDr0004_WithholdsNothing()
    {
        Assert.Equal(0m, W27(Form(), 2000m, 26, W4(exempt: true)));
    }

    // Files and certificate.

    [Fact]
    public void FormFields_AreTheCertificatesBoxes()
    {
        Assert.True(Co.IsImplemented);
        Assert.Equal(["allowance", "creditAllowance"], Co.FormFields.Select(f => f.Key));
        Assert.All(Co.FormFields, f => Assert.Equal(UsStateFormFieldKind.Money, f.Kind));
    }

    [Fact]
    public void StateFile_2026_HoldsTheGuidesFigures()
    {
        UsStateRates r = Rates("2026-07");
        Assert.True(r.HasIncomeTax);
        Assert.False(r.CarriedForward);
        Assert.Equal(20, r.NewHire.Days);
        Assert.Equal(30600m, r.Unemployment.WageBase);
        Assert.Equal(0.0153m, r.Unemployment.NewEmployerRate);
        UsProgramRates famli = Assert.Single(r.Programs);
        Assert.Equal(0.0044m, famli.EmployeeRate);
        Assert.Equal(0.0044m, famli.EmployerRate);
        Assert.Equal(184500m, famli.WageBase);
        Assert.Equal(10, famli.EmployerExemptUnder);
        Assert.Empty(r.Reciprocity);
        Assert.False(r.ResidentCredit);
    }

    [Fact]
    public void StateFile_2027_HoldsTheNewSchedule()
    {
        UsStateRates r = Rates("2027-01");
        Assert.False(r.CarriedForward);
        Assert.Equal(32100m, r.Unemployment.WageBase);
        UsProgramRates famli = Assert.Single(r.Programs);
        Assert.Equal(0.0043m, famli.EmployeeRate);
        Assert.Equal(0.0043m, famli.EmployerRate);
        Assert.Equal(192300m, famli.WageBase);
    }

    [Fact]
    public void Engine_ColoradoPay_ShowsStateUnemploymentCrossingTheWageBase_AndTheFamliLine()
    {
        // Biweekly single 3,000: 78,000 - 5,500 = 72,500 x 0.044 = 3,190.00; / 26 = 122.6923 -> 122.69.
        // Unemployment: 30,600 - 30,000 earlier = 600 taxable x 1.53% = 9.18, employer only.
        // FAMLI: 3,000 x 0.44% = 13.20 each; the company has 12 employees, so the employer share applies.
        Employee employee = UsEngineTestData.Employee("CO");
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:CO", TaxableWages = 30000m, Withheld = 0m }],
        };
        var data = new CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, UsEngineTestData.PayDate, null);

        UsPayResult result = new UsPayrollEngine().Calculate(
            UsEngineTestData.Input(employee, UsTestEditions.Load(), 3000m, yearToDate: ytd, employeeCount: 12));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:CO");
        Assert.Equal(122.69m, state.Employee);
        Assert.Equal(3000m, state.TaxableWages);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:CO");
        Assert.Equal(600m, sui.TaxableWages);
        Assert.Equal(9.18m, sui.Employer);
        Assert.Equal(0m, sui.Employee);
        UsTaxLine famli = Assert.Single(result.Taxes, t => t.Code == "program:CO:famli");
        Assert.Equal(13.20m, famli.Employee);
        Assert.Equal(13.20m, famli.Employer);
        Assert.Equal(3000m, famli.TaxableWages);
    }
}
