using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Expected values are worked by hand from the Rhode Island Division of Taxation's 2026 Withholding Tax Booklet, pages 8 to 10:
// wages less (allowances x the period's exemption), taxed by the period's table at 3.75%, 4.75% and 5.99%; the exemption is zero above the period's cutoff.
// Weekly table: 3.75% to 1,578; 59.18 + 4.75% to 3,586; 154.56 + 5.99% over. Exemption 19.23, none above 5,592.31 a week.
public class RiWithholdingTests
{
    private static readonly DateTime PayDate = new(2026, 7, 15);

    private static UsStateRates Rates(string fileId = "2026-07") =>
        UsTestEditions.Load(fileId).StateFor("RI", PayDate)!;

    private static UsStateForm Form(int allowances = 0) => new()
    {
        Fields = new Dictionary<string, string> { ["allowances"] = allowances.ToString() },
    };

    private static decimal Withhold(decimal wages, int periods, int allowances = 0, decimal supplemental = 0m, string fileId = "2026-07") =>
        new RiWithholding().Withhold(new UsStateWithholdingInput(
            Rates(fileId), wages, supplemental, periods, PayDate, Form(allowances), new UsW4(), 0m, 0m, 0m, 0m, true, "RI"));

    [Fact(DisplayName = "Booklet page 9 example: weekly 2,195.00, 1 allowance = 59.18 + 28.39 = 87.57")]
    public void Booklet_Example_Weekly2195_OneAllowance()
    {
        // 2,195.00 - 19.23 = 2,175.77; 59.18 on the first 1,578 plus 597.77 x 4.75% = 28.39; total 87.57.
        Assert.Equal(87.57m, Withhold(2195m, 52, 1));
    }

    [Fact(DisplayName = "Weekly table, 500 and no allowance: 500 x 3.75% = 18.75")]
    public void Weekly_NoAllowance_FirstBracket()
    {
        Assert.Equal(18.75m, Withhold(500m, 52, 0));
    }

    [Fact(DisplayName = "Weekly table, 500 less 2 x 19.23: 461.54 x 3.75% = 17.31")]
    public void Weekly_TwoAllowances_FirstBracket()
    {
        // 461.54 x 0.0375 = 17.30775, rounded to 17.31.
        Assert.Equal(17.31m, Withhold(500m, 52, 2));
    }

    [Fact(DisplayName = "Biweekly table, 2,000 less 3 x 38.46: 1,884.62 x 3.75% = 70.67")]
    public void Biweekly_ThreeAllowances_FirstBracket()
    {
        // 1,884.62 x 0.0375 = 70.67325.
        Assert.Equal(70.67m, Withhold(2000m, 26, 3));
    }

    [Fact(DisplayName = "Semimonthly table, 4,000 less 41.67: 128.21 + (3,958.33 - 3,419) x 4.75% = 153.83")]
    public void Semimonthly_OneAllowance_SecondBracket()
    {
        // 539.33 x 0.0475 = 25.618175; 128.21 + 25.618175 = 153.828175.
        Assert.Equal(153.83m, Withhold(4000m, 24, 1));
    }

    [Fact(DisplayName = "Monthly table, 20,000 less 2 x 83.33: 669.68 + (19,833.34 - 15,538) x 5.99% = 926.97")]
    public void Monthly_TwoAllowances_TopBracket()
    {
        // 4,295.34 x 0.0599 = 257.290866; 669.68 + 257.290866 = 926.970866.
        Assert.Equal(926.97m, Withhold(20000m, 12, 2));
    }

    [Fact(DisplayName = "Quarterly table, 15,000 less 250: 14,750 x 3.75% = 553.125 rounds up to 553.13")]
    public void Quarterly_OneAllowance_RoundsHalfUp()
    {
        Assert.Equal(553.13m, Withhold(15000m, 4, 1));
    }

    [Fact(DisplayName = "Semiannual table, 50,000 less 2 x 500: 1,538.44 + (49,000 - 41,025) x 4.75% = 1,917.25")]
    public void Semiannual_TwoAllowances_SecondBracket()
    {
        // 7,975 x 0.0475 = 378.8125; 1,538.44 + 378.8125 = 1,917.2525.
        Assert.Equal(1917.25m, Withhold(50000m, 2, 2));
    }

    [Fact(DisplayName = "Annual table, 60,000 less 2 x 1,000: 58,000 x 3.75% = 2,175.00")]
    public void Annual_TwoAllowances_FirstBracket()
    {
        Assert.Equal(2175.00m, Withhold(60000m, 1, 2));
    }

    [Fact(DisplayName = "A pay period with no table (8 a year) is annualized through the annual table: 40,000 x 3.75% / 8 = 187.50")]
    public void UnlistedPeriod_UsesTheAnnualTable()
    {
        Assert.Equal(187.50m, Withhold(5000m, 8, 0));
    }

    [Fact(DisplayName = "Weekly wages under the exemption: 19.00 - 19.23 < 0 withholds nothing")]
    public void Weekly_WagesBelowTheExemption_WithholdNothing()
    {
        Assert.Equal(0m, Withhold(19m, 52, 1));
    }

    [Fact(DisplayName = "Weekly top bracket, 4,000 less 2 x 19.23: 154.56 + (3,961.54 - 3,586) x 5.99% = 177.05")]
    public void Weekly_TwoAllowances_TopBracket()
    {
        // 375.54 x 0.0599 = 22.494846; 154.56 + 22.494846 = 177.054846.
        Assert.Equal(177.05m, Withhold(4000m, 52, 2));
    }

    [Fact(DisplayName = "Weekly wages above 5,592.31 lose the exemption: 6,000, 3 allowances = 154.56 + (6,000 - 3,586) x 5.99% = 299.16")]
    public void Weekly_AboveTheCutoff_ExemptionIsZero()
    {
        // 2,414 x 0.0599 = 144.5986; 154.56 + 144.5986 = 299.1586.
        Assert.Equal(299.16m, Withhold(6000m, 52, 3));
    }

    [Fact(DisplayName = "Weekly wages exactly 5,592.31 keep the exemption: 5,573.08 taxed 154.56 + (5,573.08 - 3,586) x 5.99% = 273.59")]
    public void Weekly_AtTheCutoff_KeepsTheExemption()
    {
        // 1,987.08 x 0.0599 = 119.026092; 154.56 + 119.026092 = 273.586092.
        Assert.Equal(273.59m, Withhold(5592.31m, 52, 1));
    }

    [Fact(DisplayName = "More than 10 allowances count as 10 (RI W-4 line 1E): weekly 1,000 less 10 x 19.23 = 807.70 x 3.75% = 30.29")]
    public void Allowances_AreCappedAtTen()
    {
        // 807.70 x 0.0375 = 30.28875.
        Assert.Equal(30.29m, Withhold(1000m, 52, 12));
    }

    [Fact(DisplayName = "Bonus with regular wages, weekly 1,000 + 1,000, 1 allowance: aggregate 1,980.77 -> 59.18 + 402.77 x 4.75% = 78.31")]
    public void Supplemental_PaidWithRegularWages_IsOnePayment()
    {
        // 402.77 x 0.0475 = 19.131575; 59.18 + 19.131575 = 78.311575. The regular wages alone are 36.78, so the bonus carries 41.53.
        Assert.Equal(78.31m, Withhold(1000m, 52, 1, 1000m));
    }

    [Fact(DisplayName = "Bonus alone (no regular wages) is withheld at the 5.99% supplemental rate: 2,000 x 5.99% = 119.80")]
    public void Supplemental_Alone_FlatRate()
    {
        Assert.Equal(119.80m, Withhold(0m, 52, 1, 2000m));
    }

    [Fact(DisplayName = "A negative amount withholds nothing")]
    public void ANegativeAmount_WithholdsNothing()
    {
        Assert.Equal(0m, Withhold(-50m, 26));
    }

    [Fact(DisplayName = "Form matches the RI W-4: line 1 allowances (lines 2 and 3 are the shared additional and exempt boxes)")]
    public void Form_MatchesTheRiW4_FieldByField()
    {
        IReadOnlyList<UsStateFormField> fields = new RiWithholding().FormFields;

        UsStateFormField allowances = Assert.Single(fields);
        Assert.Equal("allowances", allowances.Key);
        Assert.Equal(UsStateFormFieldKind.Count, allowances.Kind);
    }

    [Fact]
    public void IsImplemented_AndTheStateFileIsFilled()
    {
        Assert.True(new RiWithholding().IsImplemented);
        UsStateRates ri = Rates();
        Assert.True(ri.HasIncomeTax);
        Assert.False(ri.CarriedForward);
        Assert.Equal(30800m, ri.Unemployment.WageBase);
        Assert.Equal(0.01m, ri.Unemployment.NewEmployerRate);
        Assert.Equal(0m, ri.Unemployment.EmployeeRate);
        Assert.Equal(14, ri.NewHire.Days);
        Assert.Empty(ri.Reciprocity);
        Assert.Equal(["TDI", "JDF"], ri.Programs.Select(p => p.Code).ToArray());
        UsProgramRates tdi = ri.Programs[0];
        Assert.Equal(0.011m, tdi.EmployeeRate);
        Assert.Equal(0m, tdi.EmployerRate);
        Assert.Equal(100000m, tdi.WageBase);
        UsProgramRates jdf = ri.Programs[1];
        Assert.Equal(0m, jdf.EmployeeRate);
        Assert.Equal(0.0021m, jdf.EmployerRate);
        Assert.Equal(30800m, jdf.WageBase);
    }

    [Fact]
    public void Edition2027_CarriesTheRulesForward_AndWithholdsTheSame()
    {
        UsStateRates ri = UsTestEditions.Load("2027-01").StateFor("RI", new DateTime(2027, 1, 15))!;
        Assert.True(ri.CarriedForward);
        Assert.Equal(87.57m, Withhold(2195m, 52, 1, fileId: "2027-01"));
    }

    private static UsPayResult Run(UsYearToDate ytd, Employee employee) =>
        new UsPayrollEngine().Calculate(UsEngineTestData.Input(employee, UsTestEditions.Load(), 3000m, yearToDate: ytd));

    [Fact(DisplayName = "Through the engine: biweekly 3,000, 1 allowance; unemployment, TDI and Job Development Fund cross their wage bases")]
    public void ThroughTheEngine_StateTaxUnemploymentAcrossTheWageBase_AndEveryProgramLine()
    {
        // Biweekly 3,000 less 38.46 = 2,961.54 x 3.75% = 111.05775 -> 111.06.
        // Earlier this year 29,000 of the 30,800 base leaves 1,800: unemployment 1,800 x 1.00% = 18.00 and Job Development Fund 1,800 x 0.21% = 3.78 employer.
        // TDI earlier 99,000 of 100,000 leaves 1,000 x 1.1% = 11.00 employee.
        Employee employee = UsEngineTestData.Employee("RI", us: new UsEmployee { StateForm = Form(1) });
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes =
            [
                new UsTaxAmount { Code = "sui:RI", TaxableWages = 29000m, Withheld = 0m },
                new UsTaxAmount { Code = "program:RI:JDF", TaxableWages = 29000m, Withheld = 0m },
                new UsTaxAmount { Code = "program:RI:TDI", TaxableWages = 99000m, Withheld = 0m },
            ],
        };
        var data = new ArgoBooks.Core.Data.CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, UsEngineTestData.PayDate, null);

        UsPayResult result = Run(ytd, employee);

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:RI");
        Assert.Equal(111.06m, state.Employee);
        Assert.Equal(3000m, state.TaxableWages);
        Assert.Equal("Rhode Island income tax", state.Name);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:RI");
        Assert.Equal(1800m, sui.TaxableWages);
        Assert.Equal(18.00m, sui.Employer);
        Assert.Equal(0m, sui.Employee);
        UsTaxLine tdi = Assert.Single(result.Taxes, t => t.Code == "program:RI:TDI");
        Assert.Equal(1000m, tdi.TaxableWages);
        Assert.Equal(11.00m, tdi.Employee);
        Assert.Equal(0m, tdi.Employer);
        UsTaxLine jdf = Assert.Single(result.Taxes, t => t.Code == "program:RI:JDF");
        Assert.Equal(1800m, jdf.TaxableWages);
        Assert.Equal(3.78m, jdf.Employer);
        Assert.Equal(0m, jdf.Employee);
        Assert.Equal(
            ["federal", "futa", "medicare", "program:RI:JDF", "program:RI:TDI", "social-security", "state:RI", "sui:RI"],
            result.Taxes.Select(t => t.Code).Order().ToArray());
    }
}
