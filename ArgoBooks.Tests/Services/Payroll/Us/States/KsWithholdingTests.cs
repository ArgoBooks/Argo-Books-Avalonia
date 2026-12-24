using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Every expected value is worked by hand from the KW-100 guide (Rev. 10-24): its Esmeralda example, cells of its wage bracket tables, and arithmetic on its percentage tables.
public class KsWithholdingTests
{
    private static readonly KsWithholding Ks = new();

    private static UsStateRates Rates(string fileId = "2026-07") => UsTestEditions.Load(fileId).StateFor("KS", fileId == "2026-07" ? PayDate : new DateTime(2027, 2, 1))!;

    private static UsStateForm Form(string status, int allowances) => new()
    {
        Fields = new Dictionary<string, string> { ["filingStatus"] = status, ["allowances"] = allowances.ToString() },
    };

    private static decimal Tax(decimal wages, int periods, string status, int allowances, decimal supplemental = 0m, UsStateForm? form = null) =>
        Ks.Withhold(new UsStateWithholdingInput(Rates(), wages, supplemental, periods, PayDate, form ?? Form(status, allowances),
            new UsW4(), 0m, 0m, 0m, 0m, true, "KS"));

    [Fact]
    public void Guide_Esmeralda_MarriedSemiMonthly2000ThreeAllowances_Is41()
    {
        // Guide example: 2,000 - (18,320 + 2,320)/24 = 1,140; Table 3(b): 5.2% of (1,140 - 343) = 41.44, rounded to 41.
        Assert.Equal(41m, Tax(2000m, 24, "joint", 3));
    }

    [Theory]
    [InlineData(700, 0, 33)] // Single weekly bracket 695-705, 0 allowances, printed 33: (700-69) x 5.2% = 32.81
    [InlineData(700, 1, 24)] // same bracket, 1 allowance, printed 24: (700-176.15-69) x 5.2% = 23.65
    [InlineData(700, 2, 21)] // same bracket, 2 allowances, printed 21: (700-176.15-44.62-69) x 5.2% = 21.33
    public void Guide_SingleWeeklyWageBracketCells(decimal wages, int allowances, decimal expected) =>
        Assert.Equal(expected, Tax(wages, 52, "single", allowances));

    [Theory]
    [InlineData(1375, 0, 65)] // Single semi-monthly bracket 1,365-1,385, 0 allowances, printed 65: 49.83 + 5.58% x (1,375-1,109) = 64.67
    [InlineData(1375, 1, 44)] // 1 allowance, printed 44: (1,375-381.67-150) x 5.2% = 43.85
    [InlineData(1375, 2, 39)] // 2 allowances, printed 39: (1,375-381.67-96.67-150) x 5.2% = 38.83
    public void Guide_SingleSemiMonthlyWageBracketCells(decimal wages, int allowances, decimal expected) =>
        Assert.Equal(expected, Tax(wages, 24, "single", allowances));

    [Fact]
    public void Married_BiweeklyTable2b_TwoAllowances()
    {
        // 3,000 - 18,320/26 (704.62) = 2,295.38; Table 2(b): 92.00 + 5.58% x (2,295.38 - 2,086) = 103.68, rounded to 104.
        Assert.Equal(104m, Tax(3000m, 26, "joint", 2));
    }

    [Fact]
    public void Single_WageTooLowToWithhold_Weekly65_IsZero()
    {
        // Table 1(a): nothing is withheld up to 69 with no allowance, and the guide's bracket 0-65 prints 0.
        Assert.Equal(0m, Tax(65m, 52, "single", 0));
    }

    [Fact]
    public void Single_AllowancesCoverWholeWage_IsZero()
    {
        // 300 - 9,160/26 (352.31) is below zero, so nothing is withheld.
        Assert.Equal(0m, Tax(300m, 26, "single", 1));
    }

    [Fact]
    public void Single_WeeklyThreeAllowances_Table1a()
    {
        // Allowances: 9,160 + 2 x 2,320 = 13,800 / 52 = 265.38; 500 - 265.38 = 234.62; 5.2% x (234.62 - 69) = 8.61, rounded to 9.
        Assert.Equal(9m, Tax(500m, 52, "single", 3));
    }

    [Fact]
    public void Single_MonthlyTopBracket_Table4a()
    {
        // 10,000 - 9,160/12 (763.33) = 9,236.67; Table 4(a): 99.67 + 5.58% x (9,236.67 - 2,217) = 491.37, rounded to 491.
        Assert.Equal(491m, Tax(10000m, 12, "single", 1));
    }

    [Fact]
    public void Married_MonthlyFourAllowances_Table4b()
    {
        // Allowances: 18,320 + 2 x 2,320 = 22,960 / 12 = 1,913.33; 6,000 - 1,913.33 = 4,086.67; 5.2% x (4,086.67 - 687) = 176.78, rounded to 177.
        Assert.Equal(177m, Tax(6000m, 12, "joint", 4));
    }

    [Fact]
    public void Single_AnnualTable7a_TopBracket()
    {
        // 50,000 - 9,160 = 40,840; 1,196.00 + 5.58% x (40,840 - 26,605) = 1,990.31, rounded to 1,990.
        Assert.Equal(1990m, Tax(50000m, 1, "single", 1));
    }

    [Fact]
    public void Married_AnnualTable7b_MiddleBracket()
    {
        // 70,000 - 18,320 = 51,680; 5.2% x (51,680 - 8,240) = 2,258.88, rounded to 2,259.
        Assert.Equal(2259m, Tax(70000m, 1, "joint", 2));
    }

    [Fact]
    public void Married_SemiAnnualTable6b_TopBracket()
    {
        // 30,000 with no allowance; Table 6(b): 1,196.00 + 5.58% x (30,000 - 27,120) = 1,356.70, rounded to 1,357.
        Assert.Equal(1357m, Tax(30000m, 2, "joint", 0));
    }

    [Fact]
    public void Single_QuarterlyTable5a()
    {
        // 5,000 with no allowance: 5.2% x (5,000 - 901) = 213.15, rounded to 213.
        Assert.Equal(213m, Tax(5000m, 4, "single", 0));
    }

    [Fact]
    public void Daily_Table8a_OneAllowance()
    {
        // 100 - 9,160/260 (35.23) = 64.77; Table 8(a): 5.2% x (64.77 - 14) = 2.64, rounded to 3.
        Assert.Equal(3m, Tax(100m, 260, "single", 1));
    }

    [Fact]
    public void OtherPeriodCount_UsesTheAnnualTableScaled()
    {
        // 10 pay periods: single 3,605/10 = 360.50 free; 1,000 - 360.50 = 639.50 x 5.2% = 33.25, rounded to 33.
        Assert.Equal(33m, Tax(1000m, 10, "single", 0));
    }

    [Fact]
    public void Supplemental_SeparateBonus_Is5PercentOfThePayment()
    {
        // Guide: a bonus stated separately is withheld at 5%, so 1,000 gives 50.
        Assert.Equal(50m, Tax(0m, 26, "single", 0, supplemental: 1000m));
    }

    [Fact]
    public void Supplemental_AddsToTheRegularWagesTax()
    {
        // Biweekly 2,000, one allowance: 2,000 - 352.31 = 1,647.69 is past 1,023, so Table 2(a): 46.00 + 5.58% x (1,647.69 - 1,023) = 80.86, rounded to 81; plus the 1,000 bonus at 5% = 50.
        Assert.Equal(131m, Tax(2000m, 26, "single", 1, supplemental: 1000m));
    }

    private static decimal WeeklySingleOneAllowance_FederalAggregates(decimal wages, decimal supplemental, decimal earlierRegularWages = 0m) =>
        Ks.Withhold(new UsStateWithholdingInput(Rates(), wages, supplemental, 52, PayDate, Form("single", 1),
            new UsW4(), 0m, 0m, 0m, 0m, true, "KS", EarlierRegularWages: earlierRegularWages, FlatRateAllowed: false));

    [Fact]
    public void Supplemental_WhenFederalAddsItToTheRegularWages_GoesThroughTheFormulaWithThem()
    {
        // KW-100 page 8: Kansas follows the federal method. Weekly, one allowance: 9,160 / 52 = 176.15 free;
        // 150 + 500 - 176.15 = 473.85 is under 512, so Table 1(a): 5.2% x (473.85 - 69) = 21.05, rounded to 21, where 5% of the bonus would be 25.
        Assert.Equal(21m, WeeklySingleOneAllowance_FederalAggregates(150m, 500m));

        // The same bonus on its own check after 150 of regular pay: 21 on 650 less 0 on 150.
        Assert.Equal(21m, WeeklySingleOneAllowance_FederalAggregates(0m, 500m, earlierRegularWages: 150m));
    }

    [Fact]
    public void NoCertificate_WithholdsAtSingleWithNoAllowances()
    {
        // Guide: with no K-4 the employer withholds at the single rate with no allowances: 2,000 is past 1,023, so Table 2(a): 46.00 + 5.58% x (2,000 - 1,023) = 100.52, rounded to 101.
        Assert.Equal(101m, Tax(2000m, 26, "single", 0, form: new UsStateForm()));
    }

    [Fact]
    public void Rounding_HalfDollarGoesUp()
    {
        // Guide: 2.50 becomes 3. Single weekly 120, no allowance: 5.2% x (120 - 69) = 2.652 is 3; at 117.5: 5.2% x 48.5 = 2.522 is 3; at 108: 2.028 is 2.
        Assert.Equal(3m, Tax(117.5m, 52, "single", 0));
        Assert.Equal(2m, Tax(108m, 52, "single", 0));
    }

    [Fact]
    public void Edition2027_HoldsKdols2027WageBaseAndTheUnchangedRates()
    {
        // KDOL's rate year 2027 column gives base 15,700 and new employer 1.75%; Notice 26-11 makes no 2027 rate cut, so the KW-100 rates stand.
        UsStateRates rates = Rates("2027-01");
        Assert.False(rates.CarriedForward);
        Assert.Equal(15700m, rates.Unemployment.WageBase);
        Assert.Equal(0.0175m, rates.Unemployment.NewEmployerRate);
    }

    [Fact]
    public void FormFields_FollowTheK4()
    {
        Assert.True(Ks.IsImplemented);
        Assert.Equal(["filingStatus", "allowances"], Ks.FormFields.Select(f => f.Key).ToArray());
        UsStateFormField status = Ks.FormFields[0];
        Assert.Equal(UsStateFormFieldKind.Choice, status.Kind);
        Assert.Equal(["single", "joint"], status.Options!.Select(o => o.Key).ToArray());
        Assert.Equal(UsStateFormFieldKind.Count, Ks.FormFields[1].Kind);
    }

    [Theory]
    [InlineData("2026-07")]
    [InlineData("2027-01")]
    public void NewHire_UsesKdolPageUrlAnd20Days(string edition)
    {
        // The KDOL new hire page says "within 20 days of the hire"; the OCSE matrix lists Kansas as "Within 20 days of hire date".
        UsStateRates rates = Rates(edition);
        Assert.Equal("https://www.dol.ks.gov/employers/employer-services/new-hire-reporting", rates.NewHire.Url);
        Assert.Equal(20, rates.NewHire.Days);
        Assert.Contains(rates.Sources, x => x.Url == rates.NewHire.Url);
    }

    [Fact]
    public void Engine_KansasEmployee_ShowsStateAndUnemploymentCrossingTheWageBase()
    {
        // Biweekly 2,000, single with 1 allowance: net 1,647.69, Table 2(a) 80.86, rounded to 81. Unemployment: 15,100 - 15,000 = 100 taxable x 1.75% = 1.75. Kansas has no programs.
        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");
        Employee employee = Employee("KS", us: new UsEmployee { StateForm = Form("single", 1) });
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:KS", TaxableWages = 15000m, Withheld = 0m }],
        };
        var data = new ArgoBooks.Core.Data.CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, PayDate, null);
        var engine = new UsPayrollEngine(new FakeStates(new KsWithholding()));

        UsPayResult result = engine.Calculate(Input(employee, rates, 2000m, yearToDate: ytd));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:KS");
        Assert.Equal(81m, state.Employee);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:KS");
        Assert.Equal(100m, sui.TaxableWages);
        Assert.Equal(1.75m, sui.Employer);
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:KS", StringComparison.Ordinal));
    }
}
