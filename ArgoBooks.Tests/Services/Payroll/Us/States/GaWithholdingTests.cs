using Xunit;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

public class GaWithholdingTests
{
    private static readonly GaWithholding Ga = new();

    private static UsStateRates Rates(string edition = "2026-07") =>
        UsTestEditions.Load(edition).StateFor("GA", new DateTime(2026, 7, 15))!;

    private static UsStateForm Form(string status, int dependents = 0, int adjustments = 0) => new()
    {
        Fields =
        {
            ["filingStatus"] = status,
            ["dependents"] = dependents.ToString(),
            ["adjustmentAllowances"] = adjustments.ToString(),
        },
    };

    private static decimal Withhold(UsStateForm form, decimal wages, int periods, decimal supplemental = 0m) =>
        Ga.Withhold(new UsStateWithholdingInput(Rates(), wages, supplemental, periods, new DateTime(2026, 7, 15), form,
            new UsW4(), 0m, 0m, 0m, 0m, true, "GA"));

    [Fact]
    public void GuideExample1_MarriedOneWorking_SemiMonthly_OneDependent()
    {
        // Guide Table E example: 2,000.00 - 1,250.00 - 208.33 = 541.67; x 4.99% = 27.03.
        Assert.Equal(27.03m, Withhold(Form("marriedOneWorking", 1), 2000m, 24));
    }

    [Fact]
    public void GuideExample2_HeadOfHousehold_BiWeekly_TwoDependents_IsZero()
    {
        // Guide Table F example: 935.00 - 576.92 - 2 x 192.31 is below zero, so 0.00.
        Assert.Equal(0m, Withhold(Form("headOfHousehold", 2), 935m, 26));
    }

    [Fact]
    public void Single_Weekly_NoAllowances_TableE()
    {
        // 1,000 - 288.46 = 711.54; x 4.99% = 35.5058 -> 35.51.
        Assert.Equal(35.51m, Withhold(Form("single"), 1000m, 52));
    }

    [Fact]
    public void MarriedBothWorking_BiWeekly_TwoAllowances_UsesMarriedSeparateColumn()
    {
        // 2,500 - 576.92 - 2 x 192.31 = 1,538.46; x 4.99% = 76.7692 -> 76.77.
        Assert.Equal(76.77m, Withhold(Form("marriedBothWorking", 2), 2500m, 26));
    }

    [Fact]
    public void MarriedOneWorking_Monthly_DependentsAndAdjustmentsBothCount()
    {
        // 1 dependent + 2 adjustment allowances = 3 x 416.67 = 1,250.01; 6,000 - 2,500 - 1,250.01 = 2,249.99; x 4.99% = 112.2745 -> 112.27.
        Assert.Equal(112.27m, Withhold(Form("marriedOneWorking", 1, 2), 6000m, 12));
    }

    [Fact]
    public void HeadOfHousehold_SemiMonthly_NoAllowances_TableE()
    {
        // 4,000 - 625.00 = 3,375; x 4.99% = 168.4125 -> 168.41.
        Assert.Equal(168.41m, Withhold(Form("headOfHousehold"), 4000m, 24));
    }

    [Fact]
    public void WageBelowTheStandardDeduction_WithholdsNothing()
    {
        // 250 - 288.46 is below zero.
        Assert.Equal(0m, Withhold(Form("single"), 250m, 52));
    }

    [Fact]
    public void TopWage_Monthly_RoundsHalfCentUp()
    {
        // 50,000 - 1,250 = 48,750; x 4.99% = 2,432.625 exactly -> 2,432.63.
        Assert.Equal(2432.63m, Withhold(Form("single"), 50000m, 12));
    }

    [Fact]
    public void Quarterly_MarriedOneWorking_TableE()
    {
        // 12,000 - 7,500 = 4,500; x 4.99% = 224.55.
        Assert.Equal(224.55m, Withhold(Form("marriedOneWorking"), 12000m, 4));
    }

    [Fact]
    public void Annual_Single_OneAllowance()
    {
        // 60,000 - 15,000 - 5,000 = 40,000; x 4.99% = 1,996.00.
        Assert.Equal(1996m, Withhold(Form("single", 0, 1), 60000m, 1));
    }

    [Fact]
    public void Daily_Single_TableE()
    {
        // 200 - 41.10 = 158.90; x 4.99% = 7.9291 -> 7.93.
        Assert.Equal(7.93m, Withhold(Form("single"), 200m, 365));
    }

    [Fact]
    public void FrequencyNotInTheTable_UsesTheAnnualFigureDividedByThePeriods()
    {
        // 15,000 / 104 = 144.23; 1,000 - 144.23 = 855.77; x 4.99% = 42.7029 -> 42.70.
        Assert.Equal(42.70m, Withhold(Form("single"), 1000m, 104));
    }

    [Fact]
    public void Supplemental_IsTaxedAtTheFlatRateWithNoStandardDeduction()
    {
        // Regular 2,000 - 576.92 = 1,423.08 x 4.99% = 71.0117; bonus 5,000 x 4.99% = 249.50; together 320.5117 -> 320.51.
        Assert.Equal(320.51m, Withhold(Form("single"), 2000m, 26, 5000m));
    }

    [Fact]
    public void BonusAlone_PaysTheFlatRateEvenWhenRegularWagesAreZero()
    {
        // 1,000 x 4.99% = 49.90.
        Assert.Equal(49.90m, Withhold(Form("single"), 0m, 26, 1000m));
    }

    [Fact]
    public void NoCertificate_WithholdsAsSingleWithZeroAllowances()
    {
        // The guide: without a G-4, withhold as single with zero allowances, so the same 35.51 as the weekly single case.
        Assert.Equal(35.51m, Withhold(new UsStateForm(), 1000m, 52));
    }

    [Fact]
    public void ServicemembersReliefBox_WithholdsNothing()
    {
        UsStateForm form = Form("single");
        form.Fields["servicemembersRelief"] = "true";

        Assert.Equal(0m, Withhold(form, 1000m, 52));
    }

    [Fact]
    public void FormFields_MatchTheG4()
    {
        Assert.True(Ga.IsImplemented);
        Assert.Equal(["filingStatus", "dependents", "adjustmentAllowances", "servicemembersRelief"], Ga.FormFields.Select(f => f.Key));
        UsStateFormField status = Ga.FormFields[0];
        Assert.Equal(["single", "marriedBothWorking", "marriedOneWorking", "headOfHousehold"], status.Options!.Select(o => o.Key));
    }

    [Fact]
    public void StateFile_HoldsTheGuideAndDolFigures()
    {
        foreach (string edition in new[] { "2026-07", "2027-01" })
        {
            UsStateRates ga = UsTestEditions.Load(edition).StateFor("GA", new DateTime(2026, 7, 15))!;
            Assert.True(ga.HasIncomeTax);
            Assert.Equal(9500m, ga.Unemployment.WageBase);
            Assert.Equal(0.027m, ga.Unemployment.NewEmployerRate);
            Assert.Equal(10, ga.NewHire.Days);
            Assert.Empty(ga.Programs);
            Assert.Equal(edition == "2027-01", ga.CarriedForward);
        }
    }

    [Fact]
    public void Engine_GeorgiaPay_ShowsStateAndUnemploymentCrossingTheWageBase_AndNoProgramLines()
    {
        // Biweekly single, 3,000: 3,000 - 576.92 = 2,423.08 x 4.99% = 120.9117 -> 120.91.
        // Unemployment: 9,500 - 8,000 earlier = 1,500 taxable x 2.70% = 40.50, employer only.
        Employee employee = UsEngineTestData.Employee("GA");
        employee.Us!.StateForm = Form("single");
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:GA", TaxableWages = 8000m, Withheld = 0m }],
        };
        var data = new CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, UsEngineTestData.PayDate, null);

        UsPayResult result = new UsPayrollEngine().Calculate(
            UsEngineTestData.Input(employee, UsTestEditions.Load(), 3000m, yearToDate: ytd));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:GA");
        Assert.Equal(120.91m, state.Employee);
        Assert.Equal(3000m, state.TaxableWages);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:GA");
        Assert.Equal(1500m, sui.TaxableWages);
        Assert.Equal(40.50m, sui.Employer);
        Assert.Equal(0m, sui.Employee);
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:"));
    }
}
