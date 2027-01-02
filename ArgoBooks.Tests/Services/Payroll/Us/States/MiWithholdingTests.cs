using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Form 446 (2026): tax = 4.25% x (wages - 5,900 x exemptions / pay periods); a bonus is 4.25% with no exemptions. The guide has no worked examples, so each expected value is hand arithmetic.
public class MiWithholdingTests
{
    private static readonly UsStateRates Rates = UsTestEditions.Load("2026-07").StateFor("MI", new DateTime(2026, 7, 15))!;

    private static UsStateForm Form(int exemptions)
    {
        var form = new UsStateForm();
        form.Fields["exemptions"] = exemptions.ToString();
        return form;
    }

    private static decimal Tax(decimal wages, int periods, int exemptions, decimal bonus = 0m, bool resident = true, string home = "MI") =>
        new MiWithholding().Withhold(new UsStateWithholdingInput(Rates, wages, bonus, periods, new DateTime(2026, 7, 15),
            Form(exemptions), new UsW4(), 0m, 0m, 0m, 0m, resident, home));

    [Fact]
    public void Implemented() => Assert.True(new MiWithholding().IsImplemented);

    [Fact]
    public void FormHasOneExemptionsCountFieldLikeMiW4Line6()
    {
        UsStateFormField field = Assert.Single(new MiWithholding().FormFields);
        Assert.Equal("exemptions", field.Key);
        Assert.Equal(UsStateFormFieldKind.Count, field.Kind);
    }

    [Fact]
    public void FileCarriesTheGuideFigures()
    {
        Assert.Equal(0.0425m, Rates.Formula<MiFormula>().Rate);
        Assert.Equal(5900m, Rates.Formula<MiFormula>().PersonalExemption);
        Assert.Equal(9000m, Rates.Unemployment.WageBase);
    }

    [Theory]
    // 2,000 - 5,900/26 (226.9231) = 1,773.0769 x 4.25% = 75.3558
    [InlineData(2000, 26, 1, 75.36)]
    // No MI-W4 exemptions, weekly: 1,000 x 4.25% = 42.50
    [InlineData(1000, 52, 0, 42.50)]
    // Monthly, 2 exemptions: 11,800/12 = 983.3333; 5,000 - 983.3333 = 4,016.6667 x 4.25% = 170.7083
    [InlineData(5000, 12, 2, 170.71)]
    // Semimonthly, 3 exemptions: 17,700/24 = 737.50; 1,000 - 737.50 = 262.50 x 4.25% = 11.15625
    [InlineData(1000, 24, 3, 11.16)]
    // Weekly, 1 exemption: 5,900/52 = 113.46 exceeds 100, so nothing withheld
    [InlineData(100, 52, 1, 0)]
    // Biweekly, 10 exemptions: 59,000/26 = 2,269.23 exceeds 2,000
    [InlineData(2000, 26, 10, 0)]
    // Top wage, no exemptions: 100,000 x 4.25% = 4,250.00
    [InlineData(100000, 26, 0, 4250.00)]
    // Weekly, 4 exemptions: 23,600/52 = 453.8462; 1,500 - 453.8462 = 1,046.1538 x 4.25% = 44.4615
    [InlineData(1500, 52, 4, 44.46)]
    public void RegularWages_UseTheDirectPercentageMethod(decimal wages, int periods, int exemptions, double expected) =>
        Assert.Equal(Math.Round((decimal)expected, 2), Tax(wages, periods, exemptions));

    [Fact]
    public void Bonus_IsFlatRateWithNoExemptions()
    {
        // Bonus 1,000 x 4.25% = 42.50 even with 3 exemptions.
        Assert.Equal(42.50m, Tax(0m, 26, 3, bonus: 1000m));
    }

    [Fact]
    public void RegularPlusBonus_AddsTheTwo()
    {
        // 75.36 on 2,000 with 1 exemption biweekly, plus 42.50 on the 1,000 bonus.
        Assert.Equal(117.86m, Tax(2000m, 26, 1, bonus: 1000m));
    }

    [Theory]
    [InlineData("IL")]
    [InlineData("IN")]
    [InlineData("KY")]
    [InlineData("MN")]
    [InlineData("OH")]
    [InlineData("WI")]
    public void ReciprocalStateResidentsAreLeftToTheEnginesReciprocityRule(string home) =>
        Assert.Equal(85.00m, Tax(2000m, 26, 0, resident: false, home: home));

    [Fact]
    public void OtherNonresidentsAreWithheld() =>
        Assert.Equal(85.00m, Tax(2000m, 26, 0, resident: false, home: "FL"));

    [Fact]
    public void Engine_ShowsStateTaxAndUnemploymentCrossingTheWageBase()
    {
        // Pay 2,000 biweekly, 1 exemption: tax 75.36. Unemployment: 9,000 - 8,500 earlier = 500 taxable x 2.70% = 13.50; no employee share; no programs.
        var us = new UsEmployee();
        us.StateForm.Fields["exemptions"] = "1";
        Employee employee = UsEngineTestData.Employee("MI", us: us);
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:MI", TaxableWages = 8500m, Withheld = 0m }],
        };
        var data = new ArgoBooks.Core.Data.CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, UsEngineTestData.PayDate, null);
        var engine = new UsPayrollEngine(new FakeStates(new MiWithholding()));

        UsPayResult result = engine.Calculate(UsEngineTestData.Input(employee, UsTestEditions.Load("2026-07"), 2000m, yearToDate: ytd));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:MI");
        Assert.Equal(75.36m, state.Employee);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:MI");
        Assert.Equal(500m, sui.TaxableWages);
        Assert.Equal(13.50m, sui.Employer);
        Assert.Equal(0m, sui.Employee);
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:MI"));
    }

    [Fact]
    public void Edition2027_UsesTheTreasury2027ExemptionOf6100()
    {
        // Treasury's calendar-year page: 2027 rate 4.25%, exemption 6,100; (2,000 - 6,100 / 26) x 4.25% = 75.03.
        UsStateRates rates = UsTestEditions.Load("2027-01").StateFor("MI", new DateTime(2027, 1, 15))!;
        Assert.Equal(75.03m, new MiWithholding().Withhold(new UsStateWithholdingInput(rates, 2000m, 0m, 26, new DateTime(2027, 1, 15),
            Form(1), new UsW4(), 0m, 0m, 0m, 0m, true, "MI")));
    }
}
