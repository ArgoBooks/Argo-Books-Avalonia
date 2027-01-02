using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Expected values are worked by hand from the DFA formula method (revised 4/27/26) and read from its low income tables, never from the code.
public class ArWithholdingTests
{
    private static readonly ArWithholding Ar = new();

    private static UsStateRates Rates(string fileId = "2026-07") =>
        UsTestEditions.Load(fileId).StateFor("AR", new DateTime(2026, 7, 15))!;

    private static UsStateForm Form(int exemptions, string status = "single", int dependents = 0, bool lowIncome = false) => new()
    {
        Fields =
        {
            [UsStateForm.FilingStatusKey] = status,
            [UsStateForm.AllowancesKey] = exemptions.ToString(),
            ["dependents"] = dependents.ToString(),
            ["lowIncome"] = lowIncome ? "true" : "false",
        },
    };

    private static decimal Withhold(decimal wages, int periods, UsStateForm form, decimal supplemental = 0m) =>
        Ar.Withhold(new UsStateWithholdingInput(Rates(), wages, supplemental, periods, new DateTime(2026, 7, 15), form,
            new UsW4(), 0m, 0m, 0m, 0m, true, "AR"));

    private static decimal Cents(double value) => decimal.Parse(value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void ImplementsArkansas()
    {
        Assert.True(Ar.IsImplemented);
        Assert.Equal("AR", Ar.State);
        Assert.Contains(UsStateWithholdingRegistry.All, s => s is ArWithholding);
    }

    [Fact]
    public void GuideExample_GaryMonthly2127WithTwoExemptions()
    {
        // Guide example: 2,127 x 12 = 25,524; less 2,470 = 23,054 -> 23,050; x 3.4% = 783.70 less 287.97 = 495.73 -> 496; less 2 x 29 = 438; / 12 = 36.50.
        Assert.Equal(36.50m, Withhold(2127m, 12, Form(2)));
    }

    [Theory]
    // Weekly: 600 x 52 = 31,200; less 2,470 = 28,730 -> 28,750; x 3.7% = 1,063.75 less 367.16 = 696.59 -> 697; less 29 = 668; / 52 = 12.85.
    [InlineData(600, 52, 1, 12.85)]
    // Biweekly: 1,000 x 26 = 26,000; less 2,470 = 23,530 -> 23,550; x 3.4% = 800.70 less 287.97 = 512.73 -> 513; / 26 = 19.73.
    [InlineData(1000, 26, 0, 19.73)]
    // Semi-monthly: 3,000 x 24 = 72,000; less 2,470 = 69,530 -> 69,550; x 3.7% = 2,573.35 less 367.16 = 2,206.19 -> 2,206; less 3 x 29 = 2,119; / 24 = 88.29.
    [InlineData(3000, 24, 3, 88.29)]
    // 2% bracket, weekly: 200 x 52 = 10,400; less 2,470 = 7,930 -> 7,950; x 2% = 159.00 less 111.98 = 47.02 -> 47; / 52 = 0.90.
    [InlineData(200, 52, 0, 0.90)]
    // 3% bracket, biweekly: 600 x 26 = 15,600; less 2,470 = 13,130 -> 13,150; x 3% = 394.50 less 223.97 = 170.53 -> 171; less 29 = 142; / 26 = 5.46.
    [InlineData(600, 26, 1, 5.46)]
    // Wage too low: 100 x 52 = 5,200; less 2,470 = 2,730 -> 2,750, in the 0% bracket.
    [InlineData(100, 52, 0, 0)]
    // Credits above the tax: 47 less 5 x 29 = 145 is below zero, so nothing is withheld.
    [InlineData(200, 52, 5, 0)]
    // Top bracket, exact income: 20,000 x 12 = 240,000; less 2,470 = 237,530 (over 100,000, no lookup); x 3.7% = 8,788.61 less 79.90 = 8,708.71 -> 8,709; less 29 = 8,680; / 12 = 723.33.
    [InlineData(20000, 12, 1, 723.33)]
    // Adjustment row 94,701 to 94,800: 8,100 x 12 = 97,200; less 2,470 = 94,730 -> 94,750; x 3.7% = 3,505.75 less 369.90 = 3,135.85 -> 3,136; / 12 = 261.33.
    [InlineData(8100, 12, 0, 261.33)]
    // Row 95,901 to 96,000 (369.90 less 12 steps of 10 = 249.90): 8,200 x 12 = 98,400; less 2,470 = 95,930 -> 95,950; x 3.7% = 3,550.15 less 249.90 = 3,300.25 -> 3,300; / 12 = 275.00.
    [InlineData(8200, 12, 0, 275.00)]
    // Row 97,101 to 97,200 (369.90 less 24 steps of 10 = 129.90): 8,300 x 12 = 99,600; less 2,470 = 97,130 -> 97,150; x 3.7% = 3,594.55 less 129.90 = 3,464.65 -> 3,465; / 12 = 288.75.
    [InlineData(8300, 12, 0, 288.75)]
    // Row 97,601 and over (79.90): 8,500 x 12 = 102,000; less 2,470 = 99,530 -> 99,550; x 3.7% = 3,683.35 less 79.90 = 3,603.45 -> 3,603; / 12 = 300.25.
    [InlineData(8500, 12, 0, 300.25)]
    // Daily periods: 260 x 100 = 26,000, the same annual as the biweekly case above: 513 / 260 = 1.97.
    [InlineData(100, 260, 0, 1.97)]
    public void RegularWages_FollowTheFormula(int wages, int periods, int exemptions, double expected) =>
        Assert.Equal(Cents(expected), Withhold(wages, periods, Form(exemptions)));

    [Theory]
    [InlineData("single")]
    [InlineData("married")]
    [InlineData("head")]
    public void RegularFormula_IsTheSameForEveryFilingStatus(string status) =>
        // Monthly 2,127 with 2 exemptions is 36.50 whatever the status box says (guide example).
        Assert.Equal(36.50m, Withhold(2127m, 12, Form(2, status)));

    [Fact]
    public void Supplemental_IsThreePointSevenPercent()
    {
        // Instructions: deduct 3.7% of the bonus. 1,000 x 3.7% = 37.00 on top of the guide example's 36.50.
        Assert.Equal(73.50m, Withhold(2127m, 12, Form(2), supplemental: 1000m));

        // A bonus alone: 500 x 3.7% = 18.50.
        Assert.Equal(18.50m, Withhold(0m, 12, Form(0), supplemental: 500m));
    }

    [Theory]
    // Single, weekly, 300.50 is in row 300.01 to 301.92 of the low income table: 0 dependents 1.84, 1 dependent 1.28, 2 dependents 0.73.
    [InlineData("single", 52, 300.50, 0, 1.84)]
    [InlineData("single", 52, 300.50, 1, 1.28)]
    [InlineData("single", 52, 300.50, 2, 0.73)]
    // Single, weekly, at the bottom row 0.00 to 281.60: nothing.
    [InlineData("single", 52, 281.60, 0, 0)]
    // Single, weekly, last row 334.63 to 336.54 with 6 dependents is 0.92; a 7th dependent takes off one more credit of 29 / 52 = 0.56: 0.36.
    [InlineData("single", 52, 335, 6, 0.92)]
    [InlineData("single", 52, 335, 7, 0.36)]
    // Single, biweekly, row 596.16 to 600.00: 3.41 and 2.30 with 1 dependent.
    [InlineData("single", 26, 598, 0, 3.41)]
    [InlineData("single", 26, 598, 1, 2.30)]
    // Single, semi-monthly, row 612.51 to 616.67: 1.36 and 0.15 with 1 dependent.
    [InlineData("single", 24, 614, 0, 1.36)]
    [InlineData("single", 24, 614, 1, 0.15)]
    // Single, monthly, row 1241.68 to 1250.00: 3.89 and 1.48 with 1 dependent.
    [InlineData("single", 12, 1245, 0, 3.89)]
    [InlineData("single", 12, 1245, 1, 1.48)]
    // Head of household with 1 or no dependents, weekly, row 405.78 to 407.69: 1.83 and 1.27.
    [InlineData("head", 52, 406, 0, 1.83)]
    [InlineData("head", 52, 406, 1, 1.27)]
    // Head of household with 2 or more dependents, weekly, row 496.16 to 498.08: 3.08 for 2, 2.52 for 3, 0.85 for 6.
    [InlineData("head", 52, 497, 2, 3.08)]
    [InlineData("head", 52, 497, 3, 2.52)]
    [InlineData("head", 52, 497, 6, 0.85)]
    // Married with 1 or no dependents, weekly, row 544.24 to 546.15: 8.88 and 8.33.
    [InlineData("married", 52, 545, 0, 8.88)]
    [InlineData("married", 52, 545, 1, 8.33)]
    // Married with 2 or more dependents, weekly, row 642.32 to 644.23: 8.56 for 2, 7.44 for 4, 6.33 for 6.
    [InlineData("married", 52, 643, 2, 8.56)]
    [InlineData("married", 52, 643, 4, 7.44)]
    [InlineData("married", 52, 643, 6, 6.33)]
    public void LowIncome_ReadsTheTable(string status, int periods, double wages, int dependents, double expected) =>
        Assert.Equal(Cents(expected), Withhold((decimal)wages, periods, Form(dependents + 1, status, dependents, lowIncome: true)));

    [Fact]
    public void LowIncome_DailyPeriodsUseTheMonthlyTable()
    {
        // 57.69 x 260 = 14,999.40, or 1,249.95 a month: monthly row 1241.68 to 1250.00 is 3.89; x 12 / 260 = 0.18.
        Assert.Equal(0.18m, Withhold(57.69m, 260, Form(1, "single", 0, lowIncome: true)));
    }

    [Fact]
    public void LowIncome_AboveTheTableUsesTheRegularFormula()
    {
        // Single weekly 400 is over the table's last row (336.54): 400 x 52 = 20,800; less 2,470 = 18,330 -> 18,350; x 3.4% = 623.90 less 287.97 = 335.93 -> 336; less 29 = 307; / 52 = 5.90.
        Assert.Equal(5.90m, Withhold(400m, 52, Form(1, "single", 0, lowIncome: true)));
    }

    [Fact]
    public void LowIncomeBox_OffUsesTheRegularFormula()
    {
        // Weekly 300.50 without the box: 15,626 less 2,470 = 13,156 -> 13,150; x 3% = 394.50 less 223.97 = 170.53 -> 171; / 52 = 3.29.
        Assert.Equal(3.29m, Withhold(300.50m, 52, Form(0)));
    }

    [Fact]
    public void FormFields_MatchTheCertificate()
    {
        Assert.Equal(["filingStatus", "dependents", "allowances", "lowIncome"], Ar.FormFields.Select(f => f.Key).ToArray());
        UsStateFormField status = Ar.FormFields[0];
        Assert.Equal(["single", "married", "head"], status.Options!.Select(o => o.Key).ToArray());
    }

    [Fact]
    public void Edition2027_CarriesTheRulesForward()
    {
        UsStateRates ar = UsTestEditions.Load("2027-01").StateFor("AR", new DateTime(2027, 1, 15))!;
        Assert.True(ar.CarriedForward);
        Assert.Equal(36.50m, Ar.Withhold(new UsStateWithholdingInput(ar, 2127m, 0m, 12, new DateTime(2027, 1, 15), Form(2),
            new UsW4(), 0m, 0m, 0m, 0m, true, "AR")));
    }

    [Fact]
    public void Engine_ChargesStateUnemploymentAndNoPrograms()
    {
        // Biweekly 2,000, one exemption: 52,000 less 2,470 = 49,530 -> 49,550; x 3.7% = 1,833.35 less 367.16 = 1,466.19 -> 1,466; less 29 = 1,437; / 26 = 55.27.
        // Unemployment: 6,500 earlier leaves 500 under the 7,000 base; x 2% = 10.00.
        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");
        Employee employee = Employee("AR", us: new UsEmployee { StateForm = Form(1) });
        var ytd = new UsYearToDate { TaxableWages = new Dictionary<string, decimal> { ["sui:AR"] = 6500m } };

        UsPayResult result = new UsPayrollEngine(new UsStateWithholdingRegistry())
            .Calculate(Input(employee, rates, 2000m, yearToDate: ytd));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:AR");
        Assert.Equal(55.27m, state.Employee);
        Assert.Equal("Arkansas Department of Finance and Administration", state.AgencyName);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:AR");
        Assert.Equal(500m, sui.TaxableWages);
        Assert.Equal(10.00m, sui.Employer);
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:", StringComparison.Ordinal));
    }
}
