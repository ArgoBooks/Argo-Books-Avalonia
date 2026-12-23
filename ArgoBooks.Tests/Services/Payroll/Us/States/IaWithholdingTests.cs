using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Expected values are the Iowa withholding formulas' own examples (2026 and 2027 editions) or hand arithmetic on their published deduction tables: T1 = G - D, T2 = T1 x 3.8%, T3 = T2 - W / P, rounded at the end (the guide's 2027 example 4 only comes to 144.23 that way).
public class IaWithholdingTests
{
    private static readonly DateTime Pay2026 = new(2026, 7, 15);
    private static readonly DateTime Pay2027 = new(2027, 1, 15);

    private static readonly IaWithholding Iowa = new();

    private static UsStateForm Form(string status, decimal allowances = 0m, bool militarySpouse = false)
    {
        var form = new UsStateForm();
        form.Fields[UsStateForm.FilingStatusKey] = status;
        form.Fields[UsStateForm.AllowancesKey] = allowances.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (militarySpouse)
        {
            form.Fields["militarySpouse"] = "true";
        }

        return form;
    }

    private static decimal Tax(DateTime payDate, int periods, decimal wages, UsStateForm form, decimal supplemental = 0m)
    {
        string edition = payDate.Year == 2027 ? "2027-01" : "2026-07";
        UsStateRates rates = UsTestEditions.Load(edition).StateFor("IA", payDate)!;
        return Iowa.Withhold(new UsStateWithholdingInput(rates, wages, supplemental, periods, payDate, form, new UsW4(), 0m, 0m, 0m, 0m, true, "IA"));
    }

    private static decimal Tax2026(int periods, decimal wages, UsStateForm form, decimal supplemental = 0m) => Tax(Pay2026, periods, wages, form, supplemental);

    private static decimal Tax2027(int periods, decimal wages, UsStateForm form, decimal supplemental = 0m) => Tax(Pay2027, periods, wages, form, supplemental);

    #region 2026 formula examples

    [Theory]
    [InlineData(26, 2100, "other", 40, 59.26)]                       // Example 1: 1,600.00 x 3.8% = 60.80; 60.80 - 40/26 = 59.26
    [InlineData(26, 2100, "marriedSpouseNotWorking", 80, 38.72)]     // Example 2: 1,100.00 x 3.8% = 41.80; 41.80 - 80/26 = 38.72
    [InlineData(26, 2100, "headOfHousehold", 160, 45.15)]            // Example 3: 1,350.00 x 3.8% = 51.30; 51.30 - 160/26 = 45.15
    [InlineData(12, 5000, "other", 40, 145.50)]                      // Example 4: 3,916.67 x 3.8% = 148.83; 148.83 - 40/12 = 145.50
    [InlineData(12, 5000, "marriedSpouseNotWorking", 80, 101.00)]    // Example 5: 2,833.33 x 3.8% = 107.67; 107.67 - 80/12 = 101.00
    [InlineData(12, 5000, "headOfHousehold", 160, 114.92)]           // Example 6: 3,375.00 x 3.8% = 128.25; 128.25 - 160/12 = 114.92
    // Examples 7 to 10 (a 2023 or earlier W-4, allowances x 40) repeat examples 1, 2, 4 and 5 to the cent.
    public void Guide2026Examples(int periods, double wages, string status, double allowances, double expected) =>
        Assert.Equal(Money(expected), Tax2026(periods, Money(wages), Form(status, Money(allowances))));

    #endregion

    #region 2027 formula examples

    [Theory]
    [InlineData(26, 2100, "other", 40, 58.68)]                       // Example 1: 1,584.62 x 3.8% = 60.22; 60.22 - 40/26 = 58.68
    [InlineData(26, 2100, "marriedSpouseNotWorking", 80, 37.55)]     // Example 2: 1,069.23 x 3.8% = 40.63; 40.63 - 80/26 = 37.55
    [InlineData(26, 2100, "headOfHousehold", 160, 44.23)]            // Example 3: 1,325.96 x 3.8% = 50.39; 50.39 - 160/26 = 44.23
    [InlineData(12, 5000, "other", 40, 144.23)]                      // Example 4: 3,883.33 x 3.8% = 147.57; 147.57 - 40/12 = 144.23
    [InlineData(12, 5000, "marriedSpouseNotWorking", 80, 98.47)]     // Example 5: 2,766.67 x 3.8% = 105.13; 105.13 - 80/12 = 98.47
    [InlineData(12, 5000, "headOfHousehold", 160, 112.94)]           // Example 6: 3,322.92 x 3.8% = 126.27; 126.27 - 160/12 = 112.94
    // Examples 7 to 10 repeat examples 1, 2, 4 and 5 to the cent.
    public void Guide2027Examples(int periods, double wages, string status, double allowances, double expected) =>
        Assert.Equal(Money(expected), Tax2027(periods, Money(wages), Form(status, Money(allowances))));

    #endregion

    #region Hand cases from the published method

    [Fact]
    public void Weekly_Other_NoAllowances() =>
        // Weekly column A 250: T1 = 800 - 250 = 550; T2 = 550 x 3.8% = 20.90; no allowances.
        Assert.Equal(20.90m, Tax2026(52, 800m, Form("other")));

    [Fact]
    public void MarriedWithSpouseIncome_UsesTheOtherColumn() =>
        // Column A applies to married filing jointly with spouse earning: weekly 800 gives the same 20.90 as Other.
        Assert.Equal(20.90m, Tax2026(52, 800m, Form("marriedSpouseWorks")));

    [Fact]
    public void MissingFilingStatus_UsesTheOtherColumn() =>
        // "The employee's marital status is missing" uses column A: 800 - 250 = 550 x 3.8% = 20.90.
        Assert.Equal(20.90m, Tax2026(52, 800m, new UsStateForm()));

    [Fact]
    public void Daily_HeadOfHousehold_WithAllowances() =>
        // Daily column B 75: T1 = 200 - 75 = 125; T2 = 4.75; W/P = 52/260 = 0.20; T3 = 4.55.
        Assert.Equal(4.55m, Tax2026(260, 200m, Form("headOfHousehold", 52m)));

    [Fact]
    public void Semimonthly_Other_WithAllowances() =>
        // Semimonthly column A 541.67: T1 = 3,000 - 541.67 = 2,458.33; T2 = 93.41654 -> 93.42; W/P = 120/24 = 5; T3 = 88.42.
        Assert.Equal(88.42m, Tax2026(24, 3000m, Form("other", 120m)));

    [Fact]
    public void Annual_Other_WithAllowances() =>
        // Annual column A 13,000: T1 = 60,000 - 13,000 = 47,000; T2 = 1,786.00; T3 = 1,786.00 - 160 = 1,626.00.
        Assert.Equal(1626.00m, Tax2026(1, 60000m, Form("other", 160m)));

    [Fact]
    public void WageTooLowToWithhold_IsZero() =>
        // Weekly 200 is under the 250 deduction, so T1 is negative and nothing is withheld.
        Assert.Equal(0m, Tax2026(52, 200m, Form("other")));

    [Fact]
    public void AllowancesLargerThanTheTax_IsZero() =>
        // Biweekly 600: T1 = 100; T2 = 3.80; W/P = 400/26 = 15.38 is more than T2, so nothing is withheld.
        Assert.Equal(0m, Tax2026(26, 600m, Form("other", 400m)));

    [Fact]
    public void TopWage_Monthly_MarriedNoSpouseIncome() =>
        // Monthly column C 2,166.67: T1 = 100,000 - 2,166.67 = 97,833.33; T2 = 3,717.66654 -> 3,717.67.
        Assert.Equal(3717.67m, Tax2026(12, 100000m, Form("marriedSpouseNotWorking")));

    [Fact]
    public void QuarterlyPay_IsAnnualizedThenDividedByFour() =>
        // 9,000 x 4 = 36,000; annual column A: T1 = 23,000; T2 = 874.00; T3 = 874.00 - 160 = 714.00; / 4 = 178.50.
        Assert.Equal(178.50m, Tax2026(4, 9000m, Form("other", 160m)));

    [Fact]
    public void SemiannualPay_IsAnnualizedThenDividedByTwo() =>
        // 20,000 x 2 = 40,000; annual column C: T1 = 14,000; T2 = 532.00; T3 = 532.00 - 80 = 452.00; / 2 = 226.00.
        Assert.Equal(226.00m, Tax2026(2, 20000m, Form("marriedSpouseNotWorking", 80m)));

    [Fact]
    public void Supplemental_WithRegularWages_IsCombinedThroughTheFormula()
    {
        // Iowa's withholding page: biweekly 2,100 + 1,000 = 3,100 Other with 40 allowances; T1 = 2,600; T2 = 98.80; T3 = 98.80 - 40/26 = 97.26.
        Assert.Equal(97.26m, Tax2026(26, 2100m, Form("other", 40m), supplemental: 1000m));

        // 300 + 1,000 = 1,300; T1 = 800; T2 = 30.40; T3 = 30.40 - 40/26 = 28.86, where a flat 3.8% on the bonus would be 38.00.
        Assert.Equal(28.86m, Tax2026(26, 300m, Form("other", 40m), supplemental: 1000m));
    }

    [Fact]
    public void SupplementalAlone_PaysOnlyTheFlatRate() =>
        // Federal tax on the bonus is flat, so Iowa's is 5,000 x 3.8% = 190.00.
        Assert.Equal(190.00m, Tax2026(26, 0m, Form("other"), supplemental: 5000m));

    [Fact]
    public void SupplementalAlone_WithoutTheFederalFlatRate_IsItsOwnPaymentThroughTheFormula()
    {
        // Rule 701-307.2(1)"c": biweekly column A 500; T1 = 5,000 - 500 = 4,500; T2 = 171.00; no allowances.
        UsStateRates rates = UsTestEditions.Load("2026-07").StateFor("IA", Pay2026)!;
        decimal tax = Iowa.Withhold(new UsStateWithholdingInput(rates, 0m, 5000m, 26, Pay2026, Form("other"), new UsW4(), 0m, 0m, 0m, 0m,
            true, "IA", EarlierRegularWages: 2100m, FlatRateAllowed: false));
        Assert.Equal(171.00m, tax);
    }

    [Fact]
    public void MilitarySpouseBox_WithholdsNothing() =>
        // The IA W-4 military spouse exemption box means no Iowa tax is withheld.
        Assert.Equal(0m, Tax2026(26, 2100m, Form("other", 40m, militarySpouse: true), supplemental: 500m));

    [Fact]
    public void Weekly_2027_Other()
    {
        // 2027 weekly column A 257.69: T1 = 800 - 257.69 = 542.31; T2 = 20.60778 -> 20.61.
        Assert.Equal(20.61m, Tax2027(52, 800m, Form("other")));
    }

    [Fact]
    public void Annual_2027_HeadOfHousehold()
    {
        // 2027 annual column B 20,125: T1 = 50,000 - 20,125 = 29,875; T2 = 1,135.25; T3 = 1,135.25 - 160 = 975.25.
        Assert.Equal(975.25m, Tax2027(1, 50000m, Form("headOfHousehold", 160m)));
    }

    [Fact]
    public void Semimonthly_2027_MarriedNoSpouseIncome()
    {
        // 2027 semimonthly column C 1,116.67: T1 = 4,000 - 1,116.67 = 2,883.33; T2 = 109.56654 -> 109.57; W/P = 96/24 = 4; T3 = 105.57.
        Assert.Equal(105.57m, Tax2027(24, 4000m, Form("marriedSpouseNotWorking", 96m)));
    }

    #endregion

    #region Certificate and file figures

    [Fact]
    public void FormFields_FollowTheIaW4()
    {
        Assert.True(Iowa.IsImplemented);
        Assert.Equal("IA", Iowa.State);
        UsStateFormField status = Assert.Single(Iowa.FormFields, f => f.Key == UsStateForm.FilingStatusKey);
        Assert.Equal(UsStateFormFieldKind.Choice, status.Kind);
        Assert.Equal(["other", "headOfHousehold", "marriedSpouseWorks", "marriedSpouseNotWorking"], status.Options!.Select(o => o.Key));
        Assert.Equal(UsStateFormFieldKind.Money, Assert.Single(Iowa.FormFields, f => f.Key == UsStateForm.AllowancesKey).Kind);
        Assert.Equal(UsStateFormFieldKind.Toggle, Assert.Single(Iowa.FormFields, f => f.Key == "militarySpouse").Kind);
    }

    [Theory]
    [InlineData("2026-07", 13000, 19500, 26000, 1083.33, 1625, 2166.67)]
    [InlineData("2027-01", 13400, 20125, 26800, 1116.67, 1677.08, 2233.33)]
    public void StateFile_HoldsTheDeductionTables(string edition, double annualA, double annualB, double annualC, double monthlyA, double monthlyB, double monthlyC)
    {
        UsStateRates rates = UsTestEditions.Load(edition).StateFor("IA", edition == "2027-01" ? Pay2027 : Pay2026)!;
        Assert.True(rates.HasIncomeTax);
        Assert.False(rates.CarriedForward);
        Assert.Equal(20400m, rates.Unemployment.WageBase);
        Assert.Equal(0.01m, rates.Unemployment.NewEmployerRate);
        Assert.Equal(15, rates.NewHire.Days);
        Assert.Equal(["IL"], rates.Reciprocity);
        Assert.Empty(rates.Programs);
        Assert.Equal(3, rates.Deposits.Count);

        // The annual and monthly cells of each column on the formula's table.
        Assert.Equal(Money(annualA), Cell(rates, "other", "annual"));
        Assert.Equal(Money(annualB), Cell(rates, "headOfHousehold", "annual"));
        Assert.Equal(Money(annualC), Cell(rates, "marriedNoSpouseIncome", "annual"));
        Assert.Equal(Money(monthlyA), Cell(rates, "other", "monthly"));
        Assert.Equal(Money(monthlyB), Cell(rates, "headOfHousehold", "monthly"));
        Assert.Equal(Money(monthlyC), Cell(rates, "marriedNoSpouseIncome", "monthly"));
    }

    // InlineData holds doubles, so a value is rounded back to the cent it was written as.
    private static decimal Money(double value) => Math.Round((decimal)value, 2);

    private static decimal Cell(UsStateRates rates, string column, string period) =>
        rates.Withholding.GetProperty("deductions").GetProperty(column).GetProperty(period).GetDecimal();

    #endregion

    #region Through the engine

    [Fact]
    public void Engine_ShowsStateUnemploymentAcrossTheWageBaseAndEveryLine()
    {
        // Biweekly 2,100 Other, 40 allowances: state 59.26 (guide example 1). Iowa unemployment: 20,400 - 20,000 = 400 taxable x 1.0% = 4.00 employer.
        // Social Security 2,100 x 6.2% = 130.20, Medicare 2,100 x 1.45% = 30.45, FUTA 2,100 x 0.6% = 12.60 (employer). Iowa has no state programs.
        var us = new UsEmployee { StateForm = Form("other", 40m) };
        Employee employee = Employee("IA", us: us);
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:IA", TaxableWages = 20000m, Withheld = 0m }],
        };
        var data = new CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, PayDate, null);
        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");

        UsPayResult result = new UsPayrollEngine(new FakeStates(new IaWithholding())).Calculate(Input(employee, rates, 2100m, yearToDate: ytd));

        Assert.Equal(59.26m, Assert.Single(result.Taxes, t => t.Code == "state:IA").Employee);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:IA");
        Assert.Equal(400m, sui.TaxableWages);
        Assert.Equal(4.00m, sui.Employer);
        Assert.Equal(130.20m, Assert.Single(result.Taxes, t => t.Code == "social-security").Employee);
        Assert.Equal(30.45m, Assert.Single(result.Taxes, t => t.Code == "medicare").Employee);
        Assert.Equal(12.60m, Assert.Single(result.Taxes, t => t.Code == "futa").Employer);
        Assert.Contains(result.Taxes, t => t.Code == "federal");
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:IA"));
    }

    #endregion
}
