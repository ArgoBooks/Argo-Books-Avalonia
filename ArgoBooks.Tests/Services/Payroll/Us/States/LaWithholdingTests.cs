using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Expected values are the worked examples in R-1306 (1/26) and hand arithmetic on its formulas W = (S - D/N) x .0309, with D = 12,875 or 25,750.
public class LaWithholdingTests
{
    private static readonly DateTime PayDate = new(2026, 7, 15);

    private static UsStateRates Rates(string edition = "2026-07") => UsTestEditions.Load(edition).StateFor("LA", PayDate)!;

    private static UsStateForm Form(string? deductions, decimal decrease = 0m)
    {
        var form = new UsStateForm();
        if (deductions != null)
        {
            form.Fields["deductions"] = deductions;
        }

        if (decrease != 0m)
        {
            form.Fields["decrease"] = decrease.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return form;
    }

    private static decimal Withhold(string? deductions, decimal wages, int periods, decimal supplemental = 0m, decimal decrease = 0m, string edition = "2026-07") =>
        new LaWithholding().Withhold(new UsStateWithholdingInput(Rates(edition), wages, supplemental, periods, PayDate,
            Form(deductions, decrease), new UsW4(), 0m, 0m, 0m, 0m, true, "LA"));

    [Fact]
    public void ItIsImplementedForLouisiana()
    {
        Assert.True(new LaWithholding().IsImplemented);
        Assert.Equal("LA", new LaWithholding().State);
    }

    [Fact]
    public void Example1_Code1_Weekly_700_Is13_98() =>
        // R-1306 example 1: (700 - 12,875/52) x .0309 = 452.40 x .0309 = 13.98.
        Assert.Equal(13.98m, Withhold("1", 700m, 52));

    [Fact]
    public void Example2_Code2_Biweekly_4600_Is111_54() =>
        // R-1306 example 2: (4,600 - 25,750/26) x .0309 = 3,609.62 x .0309 = 111.54.
        Assert.Equal(111.54m, Withhold("2", 4600m, 26));

    [Fact]
    public void Formula_A_Code0_Weekly_700_Is21_63() =>
        // Formula A: 700 x .0309 = 21.63.
        Assert.Equal(21.63m, Withhold("0", 700m, 52));

    [Fact]
    public void ABlankCertificateTakesNoStandardDeduction() =>
        // L-4 instructions: no certificate means no standard deduction, so formula A: 700 x .0309 = 21.63.
        Assert.Equal(21.63m, Withhold(null, 700m, 52));

    [Fact]
    public void Formula_B_Code1_Biweekly_2000() =>
        // (2,000 - 12,875/26) x .0309 = (2,000 - 495.2308) x .0309 = 1,504.7692 x .0309 = 46.4974, so 46.50.
        Assert.Equal(46.50m, Withhold("1", 2000m, 26));

    [Fact]
    public void Formula_C_Code2_Monthly_8000() =>
        // (8,000 - 25,750/12) x .0309 = (8,000 - 2,145.8333) x .0309 = 5,854.1667 x .0309 = 180.8938, so 180.89.
        Assert.Equal(180.89m, Withhold("2", 8000m, 12));

    [Fact]
    public void Formula_C_Code2_Weekly_700() =>
        // (700 - 25,750/52) x .0309 = (700 - 495.2308) x .0309 = 204.7692 x .0309 = 6.3274, so 6.33.
        Assert.Equal(6.33m, Withhold("2", 700m, 52));

    [Fact]
    public void Formula_C_Code2_SemiMonthly_4000() =>
        // (4,000 - 25,750/24) x .0309 = (4,000 - 1,072.9167) x .0309 = 2,927.0833 x .0309 = 90.4469, so 90.45.
        Assert.Equal(90.45m, Withhold("2", 4000m, 24));

    [Fact]
    public void Formula_C_Code2_Daily_300_UsesThe365PayPeriodsOfTheGuide() =>
        // R-1306 lists 365 daily pay periods: (300 - 25,750/365) x .0309 = (300 - 70.5479) x .0309 = 229.4521 x .0309 = 7.0901, so 7.09.
        Assert.Equal(7.09m, Withhold("2", 300m, 365));

    [Fact]
    public void WageBelowTheStandardDeductionWithholdsNothing() =>
        // "If any of the variables are negative, consider it zero": 200 - 12,875/52 = 200 - 247.60 is negative, so 0.
        Assert.Equal(0m, Withhold("1", 200m, 52));

    [Fact]
    public void TopBracketWage_SemiMonthly_100000() =>
        // (100,000 - 12,875/24) x .0309 = (100,000 - 536.4583) x .0309 = 99,463.5417 x .0309 = 3,073.4234, so 3,073.42.
        Assert.Equal(3073.42m, Withhold("1", 100000m, 24));

    [Fact]
    public void SupplementalWagesJoinTheRegularWagesInOneFormula() =>
        // The guide has no separate bonus rate, so S is the whole pay: (3,000 - 12,875/26) x .0309 = 2,504.7692 x .0309 = 77.3974, so 77.40.
        Assert.Equal(77.40m, Withhold("1", 2000m, 26, supplemental: 1000m));

    [Fact]
    public void L4Line7Decrease_LowersTheTax()
    {
        // L-4 line 7: a decrease of 5.00 on the weekly 13.98 leaves 8.98.
        Assert.Equal(8.98m, Withhold("1", 700m, 52, decrease: -5m));
        // An increase of 5.00 is entered positive: 13.98 + 5.00 = 18.98.
        Assert.Equal(18.98m, Withhold("1", 700m, 52, decrease: 5m));
    }

    [Fact]
    public void L4Line7Decrease_CannotTakeTheTaxBelowZero() =>
        // "Decreases ... cannot result in an amount less than zero": 13.98 - 20.00 is floored at 0.
        Assert.Equal(0m, Withhold("1", 700m, 52, decrease: -20m));

    [Fact]
    public void FormFields_FollowTheL4()
    {
        var fields = new LaWithholding().FormFields;

        UsStateFormField deductions = Assert.Single(fields, f => f.Key == "deductions");
        Assert.Equal(UsStateFormFieldKind.Choice, deductions.Kind);
        Assert.Equal(["0", "1", "2"], deductions.Options!.Select(o => o.Key));
        Assert.Equal(UsStateFormFieldKind.Money, Assert.Single(fields, f => f.Key == "decrease").Kind);
    }

    [Fact]
    public void StateFile_HoldsTheGuideFigures()
    {
        UsStateRates la = Rates();

        Assert.True(la.HasIncomeTax);
        Assert.False(la.CarriedForward);
        // LWC 2026 rate table: wage base 7,000. The new employer rate is per industry, so the owner enters it from the LWC notice.
        Assert.Equal(7000m, la.Unemployment.WageBase);
        Assert.Equal(0m, la.Unemployment.NewEmployerRate);
        // LWC employer taxes FAQ: due the last day of the month after each quarter.
        Assert.Equal("lastDayOfMonthAfterQuarter", la.Unemployment.Due.Rule);
        Assert.Empty(la.Programs);
        Assert.Equal(20, la.NewHire.Days);
        Assert.Equal(3, la.Deposits.Count);
    }

    [Fact]
    public void Edition2027_CarriesThe2026RulesForward()
    {
        UsStateRates la = UsTestEditions.Load("2027-01").StateFor("LA", new DateTime(2027, 2, 1))!;

        Assert.True(la.CarriedForward);
        // LWC rate page: the 2027 wage base is 7,000.
        Assert.Equal(7000m, la.Unemployment.WageBase);
        Assert.Equal(13.98m, new LaWithholding().Withhold(new UsStateWithholdingInput(la, 700m, 0m, 52, new DateTime(2027, 2, 1),
            Form("1"), new UsW4(), 0m, 0m, 0m, 0m, true, "LA")));
    }

    [Fact]
    public void ThroughTheEngine_StateIncomeTaxUnemploymentAndNoPrograms()
    {
        // Biweekly 2,000, code 1: income tax 46.50 (above). SUI base 7,000 with 6,800 paid: 200 taxable; the new employer rate is 0 until the owner enters the LWC notice rate, so the tax is 200 x 0 = 0.
        // Social Security 2,000 x 6.2% = 124.00, Medicare 2,000 x 1.45% = 29.00.
        Employee employee = UsEngineTestData.Employee("LA", us: new UsEmployee { StateForm = Form("1") });
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:LA", TaxableWages = 6800m, Withheld = 0m }],
        };
        var data = new ArgoBooks.Core.Data.CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, UsEngineTestData.PayDate, null);

        UsPayResult result = new UsPayrollEngine(new UsStateWithholdingRegistry())
            .Calculate(UsEngineTestData.Input(employee, UsTestEditions.Load("2026-07"), 2000m, yearToDate: ytd));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:LA");
        Assert.Equal(46.50m, state.Employee);
        Assert.Equal(2000m, state.TaxableWages);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:LA");
        Assert.Equal(200m, sui.TaxableWages);
        Assert.Equal(0m, sui.Employer);
        Assert.Equal(124.00m, Assert.Single(result.Taxes, t => t.Code == "social-security").Employee);
        Assert.Equal(29.00m, Assert.Single(result.Taxes, t => t.Code == "medicare").Employee);
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:", StringComparison.Ordinal));
    }
}
