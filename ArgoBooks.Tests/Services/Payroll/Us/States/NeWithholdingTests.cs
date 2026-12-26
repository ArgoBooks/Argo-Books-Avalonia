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

// Expected values are the printed wage bracket cells of Nebraska Circular EN, or hand arithmetic on its percentage method tables.
public class NeWithholdingTests
{
    private static readonly DateTime Date2026 = new(2026, 7, 15);
    private static readonly DateTime Date2027 = new(2027, 2, 10);

    // Circular EN binds employers with more than 24 employees to the 1.5% floor, so the printed table cases use 25.
    private static decimal Withhold(decimal wages, int periods, string status = "single", int allowances = 0,
        decimal supplemental = 0m, string edition = "2026-07", DateTime? date = null, int employees = 25, bool documented = false)
    {
        UsPayrollRateTable table = UsTestEditions.Load(edition);
        UsStateRates rates = table.StateFor("NE", date ?? Date2026)!;
        var form = new UsStateForm();
        form.Fields[UsStateForm.FilingStatusKey] = status;
        form.Fields[UsStateForm.AllowancesKey] = allowances.ToString();
        if (documented)
        {
            form.Fields["documented"] = "true";
        }

        return new NeWithholding().Withhold(new UsStateWithholdingInput(
            rates, wages, supplemental, periods, date ?? Date2026, form, new UsW4(), 0m, 0m, 0m, 0m, true, "NE",
            CompanyEmployeeCount: employees));
    }

    [Theory]
    [InlineData(95, 0, 0.66)] // wage bracket table, weekly single, 90-100, 0 allowances
    [InlineData(135, 1, 0.50)] // weekly single, 130-140, 1 allowance
    [InlineData(745, 0, 24.68)] // weekly single, 740-750, 0 allowances
    [InlineData(235, 3, 1.66)] // percentage method gives 0.64; 1.5% rule floor is half of the 1-allowance tax 3.32 = 1.66
    public void WeeklySingle_MatchesThePublishedWageBracketTable(decimal wages, int allowances, double expected) =>
        Assert.Equal((decimal)expected, Withhold(wages, 52, allowances: allowances), 2);

    [Fact]
    public void WeeklySingle_WageUnderTheFirstBracket_WithholdsNothing() =>
        // 60 is under 66 (Table 1a), and half the one-allowance tax is 0, so the floor is 0.
        Assert.Equal(0m, Withhold(60m, 52));

    [Fact]
    public void WeeklySingle_TopBracket() =>
        // Table 1a over 1,449: 56.18 + (3,000 - 1,449) x 4.60% = 56.18 + 71.346 = 127.526.
        Assert.Equal(127.53m, Withhold(3000m, 52));

    [Fact]
    public void WeeklyMarried_TopBracket() =>
        // Table 1b over 1,595: 56.40 + (2,500 - 1,595) x 4.60% = 56.40 + 41.63 = 98.03.
        Assert.Equal(98.03m, Withhold(2500m, 52, "married"));

    [Fact]
    public void BiweeklyMarried_TwoAllowances() =>
        // 2,000 - 2 x 93.85 = 1,812.30; Table 2b 1,246 to 1,938: 28.20 + 566.30 x 4.21% = 52.04.
        Assert.Equal(52.04m, Withhold(2000m, 26, "married", 2));

    [Fact]
    public void SemimonthlySingle_OneAllowance() =>
        // 1,200 - 101.67 = 1,098.33; Table 3a 909 to 1,317: 23.35 + 189.33 x 4.21% = 31.32.
        Assert.Equal(31.32m, Withhold(1200m, 24, allowances: 1));

    [Fact]
    public void MonthlyMarried_FourAllowances() =>
        // 3,000 - 4 x 203.33 = 2,186.68; Table 4b 1,084 to 2,700: 9.06 + 1,102.68 x 3.22% = 44.57.
        Assert.Equal(44.57m, Withhold(3000m, 12, "married", 4));

    [Fact]
    public void DailySingle() =>
        // Table 8a 84 to 122: 2.16 + (100 - 84) x 4.21% = 2.8336.
        Assert.Equal(2.83m, Withhold(100m, 260));

    [Fact]
    public void AnEmployerWith24OrFewerEmployeesIsNotHeldToTheFloor()
    {
        // Circular EN: the floor is for employers with more than 24 employees, so 1,000 with 12 allowances keeps its 11.52 (see below).
        Assert.Equal(11.52m, Withhold(1000m, 52, allowances: 12, employees: 24));
        Assert.Equal(0.64m, Withhold(235m, 52, allowances: 3, employees: 1));
    }

    [Fact]
    public void DocumentationForALowerAmountLiftsTheFloor()
    {
        // Circular EN special withholding procedures: married, 8 allowances, 1,500 biweekly at a 30 employee company is 12.20 by the table; the floor raises it to 15.50 unless the employee documents the lower amount.
        Assert.Equal(15.50m, Withhold(1500m, 26, "married", 8, employees: 30));
        Assert.Equal(12.20m, Withhold(1500m, 26, "married", 8, employees: 30, documented: true));
    }

    [Fact]
    public void ManyAllowances_TheOnePointFivePercentFloorApplies() =>
        // 1,000 - 12 x 46.92 = 437.08 gives 11.52, under 1.5% of 1,000 = 15.00, and half the 1-allowance tax 33.96 is 16.98, so 15.00.
        Assert.Equal(15.00m, Withhold(1000m, 52, allowances: 12));

    [Fact]
    public void BonusPaidWithRegularWages_IsTaxedAsOnePayment() =>
        // 1,000 + 500 = 1,500 over 1,449: 56.18 + 51 x 4.60% = 58.526.
        Assert.Equal(58.53m, Withhold(1000m, 52, supplemental: 500m));

    [Fact]
    public void UnlistedPayFrequency_UsesTheAnnualTable() =>
        // 5,000 x 6 = 30,000; Table 7a 21,810 to 31,610: 560.35 + 8,190 x 4.21% = 905.15; 905.15 / 6 = 150.86.
        Assert.Equal(150.86m, Withhold(5000m, 6));

    [Fact]
    public void Year2027_UsesTheNewTables() =>
        // 2027 Table 1a 794 to 1,492: 24.66 + (1,000 - 794) x 3.93% = 32.7558.
        Assert.Equal(32.76m, Withhold(1000m, 52, edition: "2027-01", date: Date2027));

    [Fact]
    public void Year2027_AllowanceValue() =>
        // 2027 weekly allowance 48.27: 1,000 - 2 x 48.27 = 903.46; 24.66 + 109.46 x 3.93% = 28.962.
        Assert.Equal(28.96m, Withhold(1000m, 52, allowances: 2, edition: "2027-01", date: Date2027));

    [Fact]
    public void FormFields_AreStatusAllowancesAndTheDocumentationBox()
    {
        IReadOnlyList<UsStateFormField> fields = new NeWithholding().FormFields;

        Assert.Equal([UsStateForm.FilingStatusKey, UsStateForm.AllowancesKey, "documented"], fields.Select(f => f.Key));
        Assert.Equal(["single", "married"], fields[0].Options!.Select(o => o.Key));
    }

    [Fact]
    public void FileHasTheStatesFigures()
    {
        UsStateRates ne = UsTestEditions.Load("2026-07").StateFor("NE", Date2026)!;

        Assert.True(ne.HasIncomeTax);
        Assert.Equal(9000m, ne.Unemployment.WageBase);
        Assert.Equal(0.0125m, ne.Unemployment.NewEmployerRate);
        Assert.Empty(ne.Programs);
        Assert.False(UsTestEditions.Load("2027-01").StateFor("NE", Date2027)!.CarriedForward);
    }

    [Fact]
    public void Engine_ChargesStateTaxUnemploymentAcrossTheWageBaseAndNoPrograms()
    {
        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");
        Employee employee = UsEngineTestData.Employee("NE");
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:NE", TaxableWages = 8800m, Withheld = 0m }],
        };
        var data = new CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, UsEngineTestData.PayDate, null);

        var engine = new UsPayrollEngine(new FakeStates(new NeWithholding()));
        UsPayResult result = engine.Calculate(UsEngineTestData.Input(employee, rates, 3000m, yearToDate: ytd));

        // Biweekly single, no allowances: Table 2a over 2,899: 112.40 + 101 x 4.60% = 117.046.
        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:NE");
        Assert.Equal(117.05m, state.Employee);
        Assert.Equal(3000m, state.TaxableWages);

        // 9,000 - 8,800 = 200 taxable; 200 x 1.25% = 2.50, employer only.
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:NE");
        Assert.Equal(200m, sui.TaxableWages);
        Assert.Equal(2.50m, sui.Employer);
        Assert.Equal(0m, sui.Employee);

        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:", StringComparison.Ordinal));
        Assert.Contains(result.Taxes, t => t.Code == "federal");
        Assert.Contains(result.Taxes, t => t.Code == "social-security");
        Assert.Contains(result.Taxes, t => t.Code == "medicare");
        Assert.Contains(result.Taxes, t => t.Code == "futa");
    }
}
