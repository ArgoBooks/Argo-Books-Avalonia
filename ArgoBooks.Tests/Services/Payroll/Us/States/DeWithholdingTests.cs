using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Expected values are worked by hand from the Delaware Division of Revenue's Employer's Guide, Sections 14 and 17:
// annual wages less the $3,250 (single) or $6,500 (married) deduction, taxed by the 2025 table, less $110 per allowance, divided by the pay periods.
// Tax table: 0% to $2,000; 2.2% to $5,000; $66 + 3.9% to $10,000; $261 + 4.8% to $20,000; $741 + 5.2% to $25,000; $1,001 + 5.55% to $60,000; $2,943.50 + 6.6% over.
public class DeWithholdingTests
{
    private static readonly DateTime PayDate = new(2026, 7, 15);

    // Theory data is written as double literals; reading them back through text keeps 961.54 exactly 961.54.
    private static decimal Dec(double value) => decimal.Parse(value.ToString("R", System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture);

    private static UsStateRates Rates(string fileId = "2026-07") =>
        UsTestEditions.Load(fileId).StateFor("DE", PayDate)!;

    private static UsStateForm Form(string status = "single", int allowances = 0) => new()
    {
        Fields = new Dictionary<string, string> { ["filingStatus"] = status, ["allowances"] = allowances.ToString() },
    };

    private static decimal Withhold(decimal wages, int periods, string status = "single", int allowances = 0, decimal supplemental = 0m,
        string fileId = "2026-07", decimal earlierRegularWages = 0m) =>
        new DeWithholding().Withhold(new UsStateWithholdingInput(
            Rates(fileId), wages, supplemental, periods, PayDate, Form(status, allowances), new UsW4(), 0m, 0m, 0m, 0m, true, "DE",
            EarlierRegularWages: earlierRegularWages));

    [Theory]
    [InlineData(480.77, 52, 13.88)]
    [InlineData(961.54, 26, 27.77)]
    [InlineData(1041.67, 24, 30.08)]
    [InlineData(2083.33, 12, 60.17)]
    public void Guide_Example_Single1Allowance_AnnualizedWages25000(double wages, int periods, double expected)
    {
        // Guide Section 17: 25,000 - 3,250 = 21,750; $741 + 1,750 x 5.2% = 832; - $110 = $722, divided by the periods ($13.88, $27.77, $30.08, $60.17).
        Assert.Equal(Dec(expected), Withhold(Dec(wages), periods, "single", 1));
    }

    [Theory]
    [InlineData(480.77, 52, 6.52)]
    [InlineData(961.54, 26, 13.04)]
    [InlineData(1041.67, 24, 14.13)]
    [InlineData(2083.33, 12, 28.25)]
    public void Guide_Example_MarriedJoint3Allowances_AnnualizedWages25000(double wages, int periods, double expected)
    {
        // Guide Section 17: 25,000 - 6,500 = 18,500; $261 + 8,500 x 4.8% = 669; - 3 x $110 = $339, divided by the periods ($6.52, $13.04, $14.13, $28.25).
        Assert.Equal(Dec(expected), Withhold(Dec(wages), periods, "married", 3));
    }

    [Fact]
    public void Guide_Example_SeparateBonus_Single1Allowance_Weekly500_Bonus5000()
    {
        // Guide Section 14: regular 26,000 -> tax 884 - 110 = 774 (/52 = 14.88); with the bonus 31,000 -> 1,153.63 - 110 = 1,043.63; the bonus withholding is $269.63.
        Assert.Equal(14.88m, Withhold(500m, 52, "single", 1));
        Assert.Equal(269.63m, Withhold(0m, 52, "single", 1, 5000m, earlierRegularWages: 500m));
    }

    [Fact]
    public void Guide_Example_SeparateBonus_Married3Allowances_Weekly500_Bonus5000()
    {
        // Guide Section 14: regular 26,000 - 6,500 = 19,500 -> 717 - 330 = 387 (/52 = 7.44); with the bonus 24,500 -> 975 - 330 = 645; the bonus withholding is $258.00.
        Assert.Equal(7.44m, Withhold(500m, 52, "married", 3));
        Assert.Equal(258.00m, Withhold(0m, 52, "married", 3, 5000m, earlierRegularWages: 500m));
    }

    [Fact]
    public void Guide_Example_SeparateBonus_Standard3250With2Allowances_Weekly500_Bonus5000()
    {
        // Guide Section 14 third example (3,250 deduction, 2 allowances): 884 - 220 = 664 (/52 = 12.77); with the bonus 1,153.63 - 220 = 933.63; the bonus withholding is $269.63.
        Assert.Equal(12.77m, Withhold(500m, 52, "single", 2));
        Assert.Equal(269.63m, Withhold(0m, 52, "single", 2, 5000m, earlierRegularWages: 500m));
    }

    [Fact]
    public void Guide_BonusInTheSamePayment_IsOneWagePaymentForThePeriod()
    {
        // Guide Section 14: 500 + 5,000 weekly = 286,000 - 3,250 = 282,750; $2,943.50 + 222,750 x 6.6% = 17,645.00; - 110 = 17,535.00; / 52 = 337.21.
        Assert.Equal(337.21m, Withhold(500m, 52, "single", 1, 5000m));

        // 2,000 + 500 biweekly = 65,000 - 3,250 = 61,750; $2,943.50 + 1,750 x 6.6% = 3,059.00; - 110 = 2,949.00; / 26 = 113.42.
        Assert.Equal(113.42m, Withhold(2000m, 26, "single", 1, 500m));
    }

    [Fact]
    public void Single_Biweekly800_NoAllowances_Table5to10Band20k()
    {
        // 20,800 - 3,250 = 17,550; $261 + 7,550 x 4.8% = 623.40; / 26 = 23.9769 -> 23.98.
        Assert.Equal(23.98m, Withhold(800m, 26));
    }

    [Fact]
    public void Single_Monthly4000_Band25kTo60k()
    {
        // 48,000 - 3,250 = 44,750; $1,001 + 19,750 x 5.55% = 2,097.125; / 12 = 174.7604 -> 174.76.
        Assert.Equal(174.76m, Withhold(4000m, 12));
    }

    [Fact]
    public void Single_Biweekly2000_3Allowances_CreditSubtractedFromTax()
    {
        // 52,000 - 3,250 = 48,750; $1,001 + 23,750 x 5.55% = 2,319.125; - 3 x 110 = 1,989.125; / 26 = 76.5048 -> 76.50.
        Assert.Equal(76.50m, Withhold(2000m, 26, "single", 3));
    }

    [Fact]
    public void Married_Weekly1000_1Allowance()
    {
        // 52,000 - 6,500 = 45,500; $1,001 + 20,500 x 5.55% = 2,138.75; - 110 = 2,028.75; / 52 = 39.0144 -> 39.01.
        Assert.Equal(39.01m, Withhold(1000m, 52, "married", 1));
    }

    [Fact]
    public void Married_SemiMonthly3000_2Allowances_TopBracket()
    {
        // 72,000 - 6,500 = 65,500; $2,943.50 + 5,500 x 6.6% = 3,306.50; - 220 = 3,086.50; / 24 = 128.6042 -> 128.60.
        Assert.Equal(128.60m, Withhold(3000m, 24, "married", 2));
    }

    [Fact]
    public void Single_Monthly10000_TopBracket()
    {
        // 120,000 - 3,250 = 116,750; $2,943.50 + 56,750 x 6.6% = 6,689.00; / 12 = 557.4167 -> 557.42.
        Assert.Equal(557.42m, Withhold(10000m, 12));
    }

    [Theory]
    [InlineData(60, 52, "single")]
    [InlineData(62.5, 52, "single")]
    [InlineData(125, 52, "married")]
    [InlineData(0, 26, "single")]
    public void WageTooLowToWithhold_TaxableIncomeUnder2000(double wages, int periods, string status)
    {
        // 62.50 x 52 = 3,250 leaves no taxable income; 125 x 52 = 6,500 married likewise; under $2,000 taxable the table taxes nothing.
        Assert.Equal(0m, Withhold(Dec(wages), periods, status));
    }

    [Fact]
    public void WageJustOverTheStandardDeduction_AllowancesLeaveNothing()
    {
        // Weekly 100 single: 5,200 - 3,250 = 1,950, under the $2,000 zero band -> 0 even with no allowances.
        Assert.Equal(0m, Withhold(100m, 52));
    }

    [Theory]
    [InlineData(5, 6.42)]
    [InlineData(8, 0.08)]
    [InlineData(9, 0)]
    public void Allowances_ReduceTheAnnualTax_ButNeverBelowZero(int allowances, double expected)
    {
        // Weekly 500 single: annual tax 884; 5 allowances: 334 / 52 = 6.4231; 8: 4 / 52 = 0.0769; 9: 884 - 990 < 0 -> 0.
        Assert.Equal(Dec(expected), Withhold(500m, 52, "single", allowances));
    }

    [Fact]
    public void Supplemental_WithNoRegularWages_Single()
    {
        // 10,000 - 3,250 = 6,750 -> $66 + 1,750 x 3.9% = 134.25 against no regular tax.
        Assert.Equal(134.25m, Withhold(0m, 52, "single", 0, 10000m));
    }

    [Fact]
    public void Supplemental_UnderTheStandardDeduction_WithholdsNothing()
    {
        // 3,000 - 3,250 < 0 and the 0% band covers it.
        Assert.Equal(0m, Withhold(0m, 52, "single", 0, 3000m));
    }

    [Fact]
    public void ANegativeAmount_WithholdsNothing()
    {
        Assert.Equal(0m, Withhold(-50m, 26));
    }

    [Fact]
    public void Form_MatchesTheDeW4_FieldByField()
    {
        IReadOnlyList<UsStateFormField> fields = new DeWithholding().FormFields;

        UsStateFormField status = Assert.Single(fields, f => f.Key == "filingStatus");
        Assert.Equal(UsStateFormFieldKind.Choice, status.Kind);
        Assert.Equal(["single", "married"], status.Options!.Select(o => o.Key).ToArray());
        UsStateFormField allowances = Assert.Single(fields, f => f.Key == "allowances");
        Assert.Equal(UsStateFormFieldKind.Count, allowances.Kind);
        Assert.Equal(2, fields.Count);
    }

    [Fact]
    public void IsImplemented_AndTheStateFileIsFilled()
    {
        Assert.True(new DeWithholding().IsImplemented);
        UsStateRates de = Rates();
        Assert.True(de.HasIncomeTax);
        Assert.False(de.CarriedForward);
        Assert.Equal(14500m, de.Unemployment.WageBase);
        Assert.Equal(0.01m, de.Unemployment.NewEmployerRate);
        Assert.Equal(0m, de.Unemployment.EmployeeRate);
        UsProgramRates program = Assert.Single(de.Programs);
        Assert.Equal("paid-leave", program.Code);
        Assert.Equal(0.008m, program.EmployerRate);
        Assert.Equal(25, program.ReducedRateUnder);
        Assert.Equal(0.0032m, program.ReducedRate);
        Assert.Equal(184500m, program.WageBase);
        Assert.Empty(de.Reciprocity);
        Assert.Equal(20, de.NewHire.Days);
    }

    [Fact]
    public void Edition2027_CarriesTheRulesForward_AndWithholdsTheSame()
    {
        UsStateRates de = UsTestEditions.Load("2027-01").StateFor("DE", new DateTime(2027, 1, 15))!;
        Assert.True(de.CarriedForward);
        Assert.Equal(13.88m, Withhold(480.77m, 52, "single", 1, fileId: "2027-01"));
    }

    private static UsPayResult Run(int employeeCount, UsYearToDate ytd, Employee employee) =>
        new UsPayrollEngine().Calculate(UsEngineTestData.Input(employee, UsTestEditions.Load(), 3000m, yearToDate: ytd, employeeCount: employeeCount));

    [Fact]
    public void ThroughTheEngine_StateTaxUnemploymentAcrossTheWageBase_AndThePaidLeaveLine()
    {
        // Biweekly 3,000 single: 78,000 - 3,250 = 74,750; $2,943.50 + 14,750 x 6.6% = 3,917.00; / 26 = 150.6538 -> 150.65.
        // Earlier this year 13,000 of the 14,500 base leaves 1,500 x 1.00% = 15.00 employer. Paid leave: 3,000 x 0.8% = 24.00 employer.
        Employee employee = UsEngineTestData.Employee("DE", us: new UsEmployee { StateForm = Form("single") });
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:DE", TaxableWages = 13000m, Withheld = 0m }],
        };
        var data = new ArgoBooks.Core.Data.CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, UsEngineTestData.PayDate, null);

        UsPayResult result = Run(25, ytd, employee);

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:DE");
        Assert.Equal(150.65m, state.Employee);
        Assert.Equal(3000m, state.TaxableWages);
        Assert.Equal("Delaware income tax", state.Name);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:DE");
        Assert.Equal(1500m, sui.TaxableWages);
        Assert.Equal(15.00m, sui.Employer);
        Assert.Equal(0m, sui.Employee);
        UsTaxLine leave = Assert.Single(result.Taxes, t => t.Code == "program:DE:paid-leave");
        Assert.Equal(3000m, leave.TaxableWages);
        Assert.Equal(24.00m, leave.Employer);
        Assert.Equal(0m, leave.Employee);
        Assert.Equal(
            ["federal", "futa", "medicare", "program:DE:paid-leave", "social-security", "state:DE", "sui:DE"],
            result.Taxes.Select(t => t.Code).Order().ToArray());
    }

    [Fact]
    public void ThroughTheEngine_PaidLeaveEmployerShareIsWaivedUnderTenEmployees()
    {
        Employee employee = UsEngineTestData.Employee("DE", us: new UsEmployee { StateForm = Form("single") });
        UsPayResult result = Run(9, new UsYearToDate(), employee);

        UsTaxLine leave = Assert.Single(result.Taxes, t => t.Code == "program:DE:paid-leave");
        Assert.Equal(0m, leave.Employer);
    }
}
