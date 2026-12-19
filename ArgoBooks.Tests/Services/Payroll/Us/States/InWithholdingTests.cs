using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Expected values are worked by hand from Indiana Departmental Notice #1: taxable = wages - deduction constants (Tables A, B, C), tax = taxable x the year's rate, to the cent.
public class InWithholdingTests
{
    private static readonly InWithholding Withholding = new();
    private static readonly DateTime Pay2026 = new(2026, 7, 15);
    private static readonly DateTime Pay2027 = new(2027, 1, 15);

    private static UsStateRates Rates(string edition) =>
        UsTestEditions.Load(edition).StateFor("IN", edition == "2026-07" ? Pay2026 : Pay2027)!;

    private static UsStateForm Form(int personal = 0, int dependents = 0, int firstTime = 0, int adopted = 0) => new()
    {
        Fields =
        {
            ["personalExemptions"] = personal.ToString(),
            ["additionalDependents"] = dependents.ToString(),
            ["firstTimeDependents"] = firstTime.ToString(),
            ["adoptedChildren"] = adopted.ToString(),
        },
    };

    private static decimal Tax(string edition, decimal wages, int periods, UsStateForm form, decimal supplemental = 0m) =>
        Withholding.Withhold(new UsStateWithholdingInput(Rates(edition), wages, supplemental, periods,
            edition == "2026-07" ? Pay2026 : Pay2027, form, new UsW4(), 0m, 0m, 0m, 0m, true, "IN"));

    [Theory]
    [InlineData("2026-07")]
    [InlineData("2027-01")]
    public void WH1DepositOptions_Monthly30th_Early20th_AnnualJan31_PerDorBusinessFaq(string edition)
    {
        var deposits = Rates(edition).Deposits;
        Assert.Equal(3, deposits.Count);
        Assert.Contains(deposits, d => d.Frequency == UsDepositFrequency.Monthly && d.Due.Rule == "dayOfNextMonth" && d.Due.Day == 30);
        Assert.Contains(deposits, d => d.Frequency == UsDepositFrequency.MonthlyEarly && d.Due.Rule == "dayOfNextMonth" && d.Due.Day == 20);
        Assert.Contains(deposits, d => d.Frequency == UsDepositFrequency.Annually && d.Due.Rule == "annual" && d.Due.Month == 1 && d.Due.Day == 31);
    }

    [Fact]
    public void ImplementedForIndiana()
    {
        Assert.True(Withholding.IsImplemented);
        Assert.Equal("IN", Withholding.State);
    }

    [Fact]
    public void Guide2026Example_Weekly800_Constant326_92_Taxable473_08_Tax13_96()
    {
        // DN#1 (Oct. 2026) example: 473.08 x .0295 = $13.96.
        Assert.Equal(13.96m, Tax("2026-07", 800m, 52, Form(5, 3, 1, 2)));
    }

    [Fact]
    public void Guide2027Example_Weekly800_Constant326_92_Taxable473_08_Tax13_72()
    {
        // DN#1 (Jan. 2027) example: 473.08 x .029 = $13.72.
        Assert.Equal(13.72m, Tax("2027-01", 800m, 52, Form(5, 3, 1, 2)));
    }

    [Fact]
    public void Single_Biweekly_TableA1_38_46_Wages2000()
    {
        // 2000 - 38.46 = 1961.54; x .0295 = 57.86543.
        Assert.Equal(57.87m, Tax("2026-07", 2000m, 26, Form(1)));
    }

    [Fact]
    public void SemiMonthly_TableA2_83_33_Wages3000()
    {
        // 3000 - 83.33 = 2916.67; x .0295 = 86.041765.
        Assert.Equal(86.04m, Tax("2026-07", 3000m, 24, Form(2)));
    }

    [Fact]
    public void Monthly_NoExemptions_Wages5000()
    {
        // 5000 x .0295 = 147.50.
        Assert.Equal(147.50m, Tax("2026-07", 5000m, 12, Form()));
    }

    [Fact]
    public void WageBelowConstant_Weekly50_TableA3_57_69_WithholdsNothing()
    {
        Assert.Equal(0m, Tax("2026-07", 50m, 52, Form(3)));
    }

    [Fact]
    public void TopWage_Biweekly25000_TableA1_38_46_FlatRate()
    {
        // 25000 - 38.46 = 24961.54; x .0295 = 736.36543.
        Assert.Equal(736.37m, Tax("2026-07", 25000m, 26, Form(1)));
    }

    [Fact]
    public void Dependents_Biweekly_TableA2_76_92_PlusTableB4_230_77()
    {
        // 76.92 + 230.77 = 307.69; 2500 - 307.69 = 2192.31; x .0295 = 64.673145.
        Assert.Equal(64.67m, Tax("2026-07", 2500m, 26, Form(2, 4)));
    }

    [Fact]
    public void FirstTimeAndAdopted_Monthly_TableA1_83_33_TableB1_125_TableC1_250()
    {
        // 83.33 + 125.00 + 250.00 = 458.33; 4000 - 458.33 = 3541.67; x .0295 = 104.479265.
        Assert.Equal(104.48m, Tax("2026-07", 4000m, 12, Form(1, 0, 1, 1)));
    }

    [Fact]
    public void Daily_TableA5_13_70_Wages200()
    {
        // 200 - 13.70 = 186.30; x .0295 = 5.49585.
        Assert.Equal(5.50m, Tax("2026-07", 200m, 365, Form(5)));
    }

    [Fact]
    public void MoreExemptionsThanTheTable_Weekly7Personal_1000Over52()
    {
        // 7000 / 52 = 134.615, so 134.62; 1000 - 134.62 = 865.38; x .0295 = 25.52871.
        Assert.Equal(25.53m, Tax("2026-07", 1000m, 52, Form(7)));
    }

    [Fact]
    public void Supplemental_TakesNoExemptions_Weekly780WithBonus500()
    {
        // Regular: 800 - 19.23 = 780.77; x .0295 = 23.032715 -> 23.03. Bonus: 500 x .0295 = 14.75, no exemptions.
        Assert.Equal(37.78m, Tax("2026-07", 800m, 52, Form(1), supplemental: 500m));
    }

    [Fact]
    public void BonusAlone_1000_NoExemptionsEvenWhenClaimed()
    {
        Assert.Equal(29.50m, Tax("2026-07", 0m, 26, Form(5, 3), supplemental: 1000m));
    }

    [Fact]
    public void Rate2027_Monthly_5000_NoExemptions()
    {
        // 5000 x .029 = 145.00.
        Assert.Equal(145.00m, Tax("2027-01", 5000m, 12, Form()));
    }

    [Fact]
    public void FormFieldsFollowTheWh4Lines()
    {
        Assert.Equal(
            ["personalExemptions", "additionalDependents", "firstTimeDependents", "adoptedChildren"],
            Withholding.FormFields.Select(f => f.Key).ToArray());
        Assert.All(Withholding.FormFields, f => Assert.Equal(UsStateFormFieldKind.Count, f.Kind));
    }

    [Fact]
    public void SourceFile_FillsEveryMember()
    {
        foreach (string edition in new[] { "2026-07", "2027-01" })
        {
            UsStateRates rates = Rates(edition);
            Assert.True(rates.HasIncomeTax);
            Assert.Equal(9500m, rates.Unemployment.WageBase);
            Assert.Equal(0.025m, rates.Unemployment.NewEmployerRate);
            Assert.Equal(["KY", "MI", "OH", "PA", "WI"], rates.Reciprocity);
            Assert.Empty(rates.Programs);
            Assert.NotEmpty(rates.Sources);
            Assert.False(rates.CarriedForward);
        }
    }

    [Fact]
    public void Engine_Biweekly2000_StateLine_UnemploymentCrossingWageBase_NoPrograms()
    {
        // State: 2000 - 38.46 = 1961.54 x .0295 = 57.87. Unemployment: 9500 - 9400 = 100 taxable x 2.5% = 2.50.
        var employee = EmployeeInIndiana();
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:IN", TaxableWages = 9400m, Withheld = 0m }],
        };
        var data = new ArgoBooks.Core.Data.CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, UsEngineTestData.PayDate, null);

        UsPayrollRateTable edition = UsEngineTestData.Edition(Rates("2026-07"));
        var engine = new UsPayrollEngine(new FakeStates(Withholding));
        UsPayResult result = engine.Calculate(UsEngineTestData.Input(employee, edition, 2000m, yearToDate: ytd));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:IN");
        Assert.Equal(57.87m, state.Employee);
        Assert.Equal(2000m, state.TaxableWages);
        Assert.Equal("state:IN", state.AgencyId);
        Assert.Equal("Indiana Department of Revenue", state.AgencyName);

        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:IN");
        Assert.Equal(100m, sui.TaxableWages);
        Assert.Equal(2.50m, sui.Employer);
        Assert.Equal(0m, sui.Employee);
        Assert.Equal("Indiana Department of Workforce Development", sui.AgencyName);

        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:", StringComparison.Ordinal));
    }

    private static Employee EmployeeInIndiana()
    {
        var us = new UsEmployee { StateForm = Form(1) };
        return UsEngineTestData.Employee("IN", us: us);
    }
}
