using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Expected values are worked by hand from NC-30 (2026, Web 11-25): percentage method (section 27, pages 17 to 18), annualized method (page 19), supplemental wages (section 12).
public class NcWithholdingTests
{
    private static readonly UsStateRates Rates = UsTestEditions.Load("2026-07").StateFor("NC", new DateTime(2026, 7, 15))!;

    private static UsStateForm Form(string status, int allowances) => new()
    {
        Fields = new Dictionary<string, string>
        {
            [UsStateForm.FilingStatusKey] = status,
            [UsStateForm.AllowancesKey] = allowances.ToString(),
        },
    };

    private static decimal Tax(decimal wages, int periods, string status, int allowances, decimal supplemental = 0m, bool flatRateAllowed = true) =>
        new NcWithholding().Withhold(new UsStateWithholdingInput(Rates, wages, supplemental, periods, new DateTime(2026, 7, 15),
            Form(status, allowances), new UsW4(), 0m, 0m, 0m, 0m, true, "NC", FlatRateAllowed: flatRateAllowed));

    [Fact]
    public void GuideExample_WeeklyPercentage_450Single2Allowances_Is4()
    {
        // NC-30 page 18: 450.00 - (245.19 + 2 x 48.08 = 341.35) = 108.65; x .0409 = 4.44 -> 4.
        Assert.Equal(4m, Tax(450m, 52, "single", 2));
    }

    [Fact]
    public void GuideExample_Annualized_450Weekly_AnnualizedArithmeticMatches()
    {
        // NC-30 page 19: 23,400 - (12,750 + 5,000) = 5,650; x .0409 = 231.085; / 52 = 4.44 -> 4. The same pay run as 260 daily periods of 90: 231.085 / 260 = 0.89 -> 1.
        Assert.Equal(1m, Tax(90m, 260, "single", 2));
    }

    [Fact]
    public void Quarterly_AnnualizedMethod_5850()
    {
        // Page 19: 5,850 x 4 = 23,400; less 17,750 = 5,650; x .0409 = 231.085; / 4 = 57.77 -> 58.
        Assert.Equal(58m, Tax(5850m, 4, "single", 2));
    }

    [Fact]
    public void Weekly_HeadOfHousehold_600_NoAllowances_Page17()
    {
        // 600 - 367.79 = 232.21; x .0409 = 9.497 -> 9.
        Assert.Equal(9m, Tax(600m, 52, "head", 0));
    }

    [Fact]
    public void Biweekly_Single_3000_OneAllowance_Page17()
    {
        // 3,000 - (490.38 + 96.15 = 586.53) = 2,413.47; x .0409 = 98.71 -> 99.
        Assert.Equal(99m, Tax(3000m, 26, "single", 1));
    }

    [Fact]
    public void Semimonthly_MarriedUsesTheSingleTable_5000_FourAllowances_Page18()
    {
        // 5,000 - (531.25 + 4 x 104.17 = 947.93) = 4,052.07; x .0409 = 165.73 -> 166.
        Assert.Equal(166m, Tax(5000m, 24, "married", 4));
    }

    [Fact]
    public void Monthly_WageBelowTheStandardDeduction_WithholdsNothing()
    {
        // 1,000 - 1,062.50 is below zero, so no tax.
        Assert.Equal(0m, Tax(1000m, 12, "single", 0));
    }

    [Fact]
    public void Monthly_TopWage_HeadOfHousehold_50000_Page18()
    {
        // 50,000 - 1,593.75 = 48,406.25; x .0409 = 1,979.82 -> 1,980.
        Assert.Equal(1980m, Tax(50000m, 12, "head", 0));
    }

    [Fact]
    public void Weekly_MoreThanTenAllowances_PercentageMethodHasNoLimit()
    {
        // 2,000 - (245.19 + 12 x 48.08 = 822.15) = 1,177.85; x .0409 = 48.17 -> 48.
        Assert.Equal(48m, Tax(2000m, 52, "single", 12));
    }

    [Fact]
    public void NoCertificate_WithholdsAsSingleWithNoAllowances()
    {
        // NC-4 instructions: no certificate means single, no allowances. 450 - 245.19 = 204.81; x .0409 = 8.38 -> 8.
        decimal tax = new NcWithholding().Withhold(new UsStateWithholdingInput(Rates, 450m, 0m, 52, new DateTime(2026, 7, 15),
            new UsStateForm(), new UsW4(), 0m, 0m, 0m, 0m, true, "NC"));
        Assert.Equal(8m, tax);
    }

    [Fact]
    public void Supplemental_FlatRateWhenRegularWagesAreWithheld()
    {
        // Section 12 method (a): regular tax 4 (page 18 example) + 1,000 x 4.09% = 40.90 -> 41; total 45.
        Assert.Equal(45m, Tax(450m, 52, "single", 2, supplemental: 1000m));
    }

    [Fact]
    public void Supplemental_NothingWithheldFromRegularWages_UsesCombinedMethod()
    {
        // Section 12 method (b) with no regular tax: 1,000 - 245.19 = 754.81; x .0409 = 30.87 -> 31.
        Assert.Equal(31m, Tax(0m, 52, "single", 0, supplemental: 1000m, flatRateAllowed: false));
    }

    [Fact]
    public void FormFields_AreFilingStatusAndAllowances()
    {
        IReadOnlyList<UsStateFormField> fields = new NcWithholding().FormFields;

        Assert.Equal([UsStateForm.FilingStatusKey, UsStateForm.AllowancesKey], fields.Select(f => f.Key));
        Assert.Equal(["single", "head", "married"], fields[0].Options!.Select(o => o.Key));
    }

    [Fact]
    public void Engine_BiweeklyNorthCarolinaPay_ShowsStateTaxAndUnemploymentCrossingTheBase()
    {
        // Biweekly 3,000, single 2 allowances: 3,000 - (490.38 + 192.30) = 2,317.32; x .0409 = 94.78 -> 95.
        // Unemployment: 34,200 - 33,000 earlier = 1,200 taxable; x 1% new employer rate = 12.00. North Carolina has no state programs.
        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");
        var employee = Employee("NC");
        employee.Us!.StateForm = Form("single", 2);
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:NC", TaxableWages = 33000m, Withheld = 0m }],
        };
        var data = new ArgoBooks.Core.Data.CompanyData();
        data.Employees.Add(employee);

        UsPayResult result = new UsPayrollEngine().Calculate(Input(employee, rates, 3000m,
            yearToDate: UsYearToDate.For(data, employee, PayDate, null)));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:NC");
        Assert.Equal(95m, state.Employee);
        Assert.Equal(3000m, state.TaxableWages);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:NC");
        Assert.Equal(1200m, sui.TaxableWages);
        Assert.Equal(12.00m, sui.Employer);
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:NC"));
    }

    [Fact]
    public void Rate2027_Is3Point59Percent()
    {
        // NC-30 (2027, Web 12-26): 3.49% + 0.1% = 3.59%. Biweekly 2,000 single, no allowances: 2,000 - 490.38 = 1,509.62; x .0359 = 54.195 -> 54.
        UsStateRates nc = UsTestEditions.Load("2027-01").StateFor("NC", new DateTime(2027, 1, 15))!;
        decimal tax = new NcWithholding().Withhold(new UsStateWithholdingInput(nc, 2000m, 0m, 26, new DateTime(2027, 1, 15),
            Form("single", 0), new UsW4(), 0m, 0m, 0m, 0m, true, "NC"));

        Assert.False(nc.CarriedForward);
        Assert.Equal(0.0359m, nc.Withholding.GetProperty("supplementalRate").GetDecimal());
        Assert.Equal(54m, tax);
    }

    [Fact]
    public void Unemployment_2027_WageBase35600_CrossingTheBase_Only600Taxable()
    {
        // DES 2027 row: $35,600 wage base, beginning employers 1.000%. 35,600 - 35,000 earlier = 600 taxable; x 1% = 6.00.
        UsStateRates nc = UsTestEditions.Load("2027-01").StateFor("NC", new DateTime(2027, 1, 15))!;
        Assert.Equal(35600m, nc.Unemployment.WageBase);
        Assert.Equal(0.01m, nc.Unemployment.NewEmployerRate);
        var earlier = new UsYearToDate { TaxableWages = new Dictionary<string, decimal> { ["sui:NC"] = 35000m } };
        UsTaxLine line = UsUnemployment.Calculate(nc, 3000m, earlier, null);
        Assert.Equal(600m, line.TaxableWages);
        Assert.Equal(6.00m, line.Employer);
    }
}
