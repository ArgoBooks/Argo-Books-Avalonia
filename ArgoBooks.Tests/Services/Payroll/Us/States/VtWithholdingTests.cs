using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Expected values are GB-1210-2026's worked example, its printed wage bracket cells, or hand arithmetic on its percentage method tables.
public class VtWithholdingTests
{
    private static readonly DateTime Date2026 = new(2026, 7, 15);
    private static readonly DateTime Date2027 = new(2027, 2, 10);

    private static decimal Withhold(decimal wages, int periods, string status = "single", int allowances = 0,
        decimal supplemental = 0m, decimal federal = 0m, decimal federalRegular = 0m, string edition = "2026-07", DateTime? date = null)
    {
        UsPayrollRateTable table = UsTestEditions.Load(edition);
        UsStateRates rates = table.StateFor("VT", date ?? Date2026)!;
        var form = new UsStateForm();
        form.Fields[UsStateForm.FilingStatusKey] = status;
        form.Fields[UsStateForm.AllowancesKey] = allowances.ToString();

        return new VtWithholding().Withhold(new UsStateWithholdingInput(
            rates, wages, supplemental, periods, date ?? Date2026, form, new UsW4(), federal, federalRegular, 0m, 0m, true, "VT"));
    }

    [Fact]
    public void GuideExample_WeeklyMarriedTwoAllowances() =>
        // GB-1210 page 6: 1,800 - 2 x 103.85 = 1,592.30; (1,592.30 - 226) x 3.35% = 45.77.
        Assert.Equal(45.77m, Withhold(1800m, 52, "marriedJointly", 2));

    [Theory]
    [InlineData("single", 227.5, 0, 5)] // chart weekly single 220 to 235, 0 exemptions; percentage method (227.5 - 75) x 3.35% = 5.11
    [InlineData("single", 242.5, 1, 2)] // chart weekly single 235 to 250, 1 exemption; (242.5 - 103.85 - 75) x 3.35% = 2.13
    [InlineData("marriedJointly", 502.5, 2, 2)] // chart weekly married 495 to 510, 2 exemptions; (502.5 - 207.70 - 226) x 3.35% = 2.30
    public void WageBracketChart_AgreesWithThePercentageMethodToTheWholeDollar(string status, double midpoint, int allowances, int chart) =>
        Assert.InRange(Withhold((decimal)midpoint, 52, status, allowances), chart - 0.5m, chart + 0.5m);

    [Fact]
    public void WeeklySingle_NoAllowances() =>
        // Weekly single over 75: 0 + (500 - 75) x 3.35% = 14.2375.
        Assert.Equal(14.24m, Withhold(500m, 52));

    [Fact]
    public void WeeklySingle_WageUnderTheFirstBracket_WithholdsNothing() =>
        // 70 is under the 75 start of the weekly single table.
        Assert.Equal(0m, Withhold(70m, 52));

    [Fact]
    public void WeeklySingle_AllowancesTakeWagesBelowTheTable() =>
        // 200 - 3 x 103.85 = -111.55, under 75.
        Assert.Equal(0m, Withhold(200m, 52, allowances: 3));

    [Fact]
    public void WeeklySingle_TopBracket() =>
        // Weekly single over 5,004: 319.25 + (6,000 - 5,004) x 8.75% = 319.25 + 87.15 = 406.40.
        Assert.Equal(406.40m, Withhold(6000m, 52));

    [Fact]
    public void BiweeklyMarried_OneAllowance() =>
        // 3,000 - 207.69 = 2,792.31; biweekly married over 453: (2,792.31 - 453) x 3.35% = 78.368.
        Assert.Equal(78.37m, Withhold(3000m, 26, "marriedJointly", 1));

    [Fact]
    public void SemimonthlySingle_TwoAllowances() =>
        // 3,000 - 2 x 225.00 = 2,550; semimonthly single 2,278 to 5,282: 70.82 + (2,550 - 2,278) x 6.60% = 88.772.
        Assert.Equal(88.77m, Withhold(3000m, 24, "single", 2));

    [Fact]
    public void MonthlySingle_OneAllowance() =>
        // 6,000 - 450 = 5,550; monthly single 4,556 to 10,565: 141.67 + (5,550 - 4,556) x 6.60% = 207.274.
        Assert.Equal(207.27m, Withhold(6000m, 12, "single", 1));

    [Fact]
    public void MonthlyMarried_TopBracket() =>
        // Monthly married over 26,985: 1,576.26 + (30,000 - 26,985) x 8.75% = 1,840.0725.
        Assert.Equal(1840.07m, Withhold(30000m, 12, "marriedJointly"));

    [Fact]
    public void QuarterlySingle() =>
        // Quarterly single 13,669 to 31,694: 425.05 + (20,000 - 13,669) x 6.60% = 842.896.
        Assert.Equal(842.90m, Withhold(20000m, 4));

    [Fact]
    public void AnnualMarried_TwoAllowances() =>
        // 100,000 - 2 x 5,400 = 89,200; annual married 11,775 to 96,475: 0 + (89,200 - 11,775) x 3.35% = 2,593.7375.
        Assert.Equal(2593.74m, Withhold(100000m, 1, "marriedJointly", 2));

    [Fact]
    public void DailySingle() =>
        // Daily single 210.30 to 487.60: 6.54 + (300 - 210.30) x 6.60% = 12.4602.
        Assert.Equal(12.46m, Withhold(300m, 260));

    [Fact]
    public void MarriedFilingSeparately_UsesTheMarriedTable() =>
        // Civil union and married partners use the Married table: weekly married (1,000 - 226) x 3.35% = 25.929.
        Assert.Equal(25.93m, Withhold(1000m, 52, "marriedSeparately"));

    [Fact]
    public void MarriedButWithholdAtHigherSingleRate_UsesTheSingleTable() =>
        // Weekly single (1,000 - 75) x 3.35% = 30.9875.
        Assert.Equal(30.99m, Withhold(1000m, 52, "marriedHigherSingle"));

    [Fact]
    public void Bonus_IsThirtyPercentOfItsFederalWithholding() =>
        // Regular 1,000 weekly single: 30.9875; bonus federal tax 300 - 80 = 220 at 30% = 66; total 96.9875.
        Assert.Equal(96.99m, Withhold(1000m, 52, supplemental: 500m, federal: 300m, federalRegular: 80m));

    [Fact]
    public void BonusOnly_IsThirtyPercentOfItsFederalWithholding() =>
        // No regular wages: 30% of the federal 110 on the bonus = 33.00.
        Assert.Equal(33.00m, Withhold(0m, 52, supplemental: 500m, federal: 110m));

    [Fact]
    public void UnlistedPayFrequency_UsesTheAnnualTable() =>
        // 5,000 x 6 = 30,000; annual single 3,925 to 54,675: (30,000 - 3,925) x 3.35% = 873.51; 873.51 / 6 = 145.585.
        Assert.Equal(145.59m, Withhold(5000m, 6));

    [Fact]
    public void Year2027_RepeatsThe2026Tables() =>
        // Carried forward: weekly single (500 - 75) x 3.35% = 14.2375.
        Assert.Equal(14.24m, Withhold(500m, 52, edition: "2027-01", date: Date2027));

    [Fact]
    public void FormFields_AreStatusAndAllowances()
    {
        IReadOnlyList<UsStateFormField> fields = new VtWithholding().FormFields;

        Assert.Equal([UsStateForm.FilingStatusKey, UsStateForm.AllowancesKey], fields.Select(f => f.Key));
        Assert.Equal(["single", "marriedJointly", "marriedSeparately", "marriedHigherSingle"], fields[0].Options!.Select(o => o.Key));
    }

    [Fact]
    public void FileHasTheStatesFigures()
    {
        UsStateRates vt = UsTestEditions.Load("2026-07").StateFor("VT", Date2026)!;

        Assert.True(vt.HasIncomeTax);
        Assert.Equal(15400m, vt.Unemployment.WageBase);
        Assert.Equal(0.01m, vt.Unemployment.NewEmployerRate);
        Assert.Equal(10, vt.NewHire.Days);
        Assert.True(vt.ResidentCredit);
        Assert.Empty(vt.Reciprocity);
        UsProgramRates program = Assert.Single(vt.Programs);
        Assert.Equal("child-care", program.Code);
        Assert.Equal(0.0044m, program.EmployerRate);
        Assert.False(vt.CarriedForward);

        UsStateRates vt2027 = UsTestEditions.Load("2027-01").StateFor("VT", Date2027)!;
        Assert.Equal(16100m, vt2027.Unemployment.WageBase);
        Assert.True(vt2027.CarriedForward);
    }

    [Fact]
    public void Engine_ChargesStateTaxUnemploymentAcrossTheWageBaseAndTheChildCareContribution()
    {
        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");
        Employee employee = UsEngineTestData.Employee("VT");
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:VT", TaxableWages = 15000m, Withheld = 0m }],
        };
        var data = new CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, UsEngineTestData.PayDate, null);

        var engine = new UsPayrollEngine(new FakeStates(new VtWithholding()));
        UsPayResult result = engine.Calculate(UsEngineTestData.Input(employee, rates, 3000m, yearToDate: ytd));

        // Biweekly single, no allowances: 65.39 + (3,000 - 2,103) x 6.60% = 124.592.
        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:VT");
        Assert.Equal(124.59m, state.Employee);
        Assert.Equal(3000m, state.TaxableWages);

        // 15,400 - 15,000 = 400 taxable; 400 x 1% = 4.00, employer only.
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:VT");
        Assert.Equal(400m, sui.TaxableWages);
        Assert.Equal(4.00m, sui.Employer);
        Assert.Equal(0m, sui.Employee);

        // Child Care Contribution: 3,000 x 0.44% = 13.20, employer only unless the owner types an amount withheld.
        UsTaxLine program = Assert.Single(result.Taxes, t => t.Code == "program:VT:child-care");
        Assert.Equal(3000m, program.TaxableWages);
        Assert.Equal(13.20m, program.Employer);
        Assert.Equal(0m, program.Employee);

        Assert.Contains(result.Taxes, t => t.Code == "federal");
        Assert.Contains(result.Taxes, t => t.Code == "social-security");
        Assert.Contains(result.Taxes, t => t.Code == "medicare");
        Assert.Contains(result.Taxes, t => t.Code == "futa");
    }
}
