using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Publication W-166 (1/26) alternate method: annual wages less a standard deduction that phases out, less 400 per exemption, taxed on the schedule, divided by the periods. Expected values are the guide's three examples or hand arithmetic.
public class WiWithholdingTests
{
    private static readonly UsStateRates Rates = UsTestEditions.Load("2026-07").StateFor("WI", new DateTime(2026, 7, 15))!;

    private static UsStateForm Form(string status, int exemptions)
    {
        var form = new UsStateForm();
        form.Fields["filingStatus"] = status;
        form.Fields["allowances"] = exemptions.ToString();
        return form;
    }

    private static decimal Tax(decimal wages, int periods, string status, int exemptions, decimal bonus = 0m) =>
        new WiWithholding().Withhold(new UsStateWithholdingInput(Rates, wages, bonus, periods, new DateTime(2026, 7, 15),
            Form(status, exemptions), new UsW4(), 0m, 0m, 0m, 0m, true, "WI"));

    [Fact]
    public void Implemented() => Assert.True(new WiWithholding().IsImplemented);

    [Fact]
    public void FormMatchesWt4StatusAndExemptions()
    {
        var fields = new WiWithholding().FormFields;
        UsStateFormField status = Assert.Single(fields, f => f.Key == "filingStatus");
        Assert.Equal(UsStateFormFieldKind.Choice, status.Kind);
        Assert.Equal(["single", "married", "marriedHigherSingle"], status.Options!.Select(o => o.Key));
        UsStateFormField exemptions = Assert.Single(fields, f => f.Key == "allowances");
        Assert.Equal(UsStateFormFieldKind.Count, exemptions.Kind);
    }

    [Fact]
    public void FileCarriesTheGuideFigures()
    {
        Assert.Equal(14000m, Rates.Unemployment.WageBase);
    }

    [Fact]
    public void Edition2027_HoldsTheDwd2027UnemploymentFigures()
    {
        // DWD 2027 schedule: wage base 14,000; new employer 2.50% basic + 0.55% solvency = 3.05% for payroll under 500,000.
        UsStateRates wi = UsTestEditions.Load("2027-01").StateFor("WI", new DateTime(2027, 1, 15))!;
        Assert.Equal(14000m, wi.Unemployment.WageBase);
        Assert.Equal(0.0305m, wi.Unemployment.NewEmployerRate);
    }

    [Theory]
    // Guide example 1: single, weekly 350, 1 exemption: 394.65 / 52 = 7.59
    [InlineData(350, 52, "single", 1, 7.59)]
    // Guide example 2: single, weekly 500, 3 exemptions: 745.78 / 52 = 14.34
    [InlineData(500, 52, "single", 3, 14.34)]
    // Guide example 3: married, biweekly 1,000, 3 exemptions: 574.16 / 26 = 22.08
    [InlineData(1000, 26, "married", 3, 22.08)]
    // Married but withhold at the single rate, biweekly 1,500, 2 exemptions: 39,000 - 4,155.60 - 800 = 34,044.40; 1,045.04 + 5.3% x 8,524.40 = 1,496.83; / 26 = 57.57
    [InlineData(1500, 26, "marriedHigherSingle", 2, 57.57)]
    // Married, monthly 3,000, 2 exemptions: 36,000 - 7,406.40 - 800 = 27,793.60; 1,045.04 + 5.3% x 2,273.60 = 1,165.54; / 12 = 97.13
    [InlineData(3000, 12, "married", 2, 97.13)]
    // Single, semimonthly 1,000, 1 exemption: 24,000 - 5,955.60 - 400 = 17,644.40; 451.70 + 4.65% x 4,884.40 = 678.82; / 24 = 28.28
    [InlineData(1000, 24, "single", 1, 28.28)]
    // Wage too low: single weekly 100, 5,200 less the 6,702 deduction is below zero
    [InlineData(100, 52, "single", 0, 0)]
    // Wage too low: married weekly 150, 7,800 is under the 9,461 deduction
    [InlineData(150, 52, "married", 1, 0)]
    // Top bracket: single monthly 30,000, 360,000 with no deduction; 14,582.83 + 7.65% x 79,050 = 20,630.16; / 12 = 1,719.18
    [InlineData(30000, 12, "single", 0, 1719.18)]
    // Many exemptions: single weekly 350, 10 exemptions: 11,548.40 - 4,000 = 7,548.40 x 3.54% = 267.22; / 52 = 5.14
    [InlineData(350, 52, "single", 10, 5.14)]
    // Married near the phase-out end: biweekly 2,800, 72,800 - 46.40 = 72,753.60; 1,045.04 + 5.3% x 47,233.60 = 3,548.42; / 26 = 136.48
    [InlineData(2800, 26, "married", 0, 136.48)]
    // Married weekly 1,200, 3 exemptions: 62,400 - 2,126.40 - 1,200 = 59,073.60; 1,045.04 + 5.3% x 33,553.60 = 2,823.38; / 52 = 54.30
    [InlineData(1200, 52, "married", 3, 54.30)]
    public void RegularWages_UseTheAlternateMethod(decimal wages, int periods, string status, int exemptions, double expected) =>
        Assert.Equal(Math.Round((decimal)expected, 2), Tax(wages, periods, status, exemptions));

    [Fact]
    public void Bonus_IsAddedToTheRegularWagesAsOnePayment()
    {
        // Single biweekly 2,000 plus 1,000 bonus, 1 exemption: 78,000 has no deduction; 77,600 net; 1,045.04 + 5.3% x 52,080 = 3,805.28; / 26 = 146.36
        Assert.Equal(146.36m, Tax(2000m, 26, "single", 1, bonus: 1000m));
    }

    [Fact]
    public void NoCertificate_IsSingleWithNoExemptions()
    {
        // Weekly 500, single, 0 exemptions: 26,000 - 5,715.60 = 20,284.40; 451.70 + 4.65% x 7,524.40 = 801.58; / 52 = 15.415, which rounds up to 15.42
        decimal tax = new WiWithholding().Withhold(new UsStateWithholdingInput(Rates, 500m, 0m, 52, new DateTime(2026, 7, 15),
            new UsStateForm(), new UsW4(), 0m, 0m, 0m, 0m, true, "WI"));
        Assert.Equal(15.42m, tax);
    }

    [Fact]
    public void Engine_ShowsStateTaxAndUnemploymentCrossingTheWageBase()
    {
        // Biweekly 2,000, single, 1 exemption: 52,000 - 2,595.60 - 400 = 49,004.40; 1,045.04 + 5.3% x 23,484.40 = 2,289.71; / 26 = 88.07.
        // Unemployment: 14,000 - 13,500 earlier = 500 taxable x 2.5% = 12.50; no employee share; no programs.
        var us = new UsEmployee();
        us.StateForm.Fields["filingStatus"] = "single";
        us.StateForm.Fields["allowances"] = "1";
        Employee employee = UsEngineTestData.Employee("WI", us: us);
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:WI", TaxableWages = 13500m, Withheld = 0m }],
        };
        var data = new ArgoBooks.Core.Data.CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, UsEngineTestData.PayDate, null);
        var engine = new UsPayrollEngine(new FakeStates(new WiWithholding()));

        UsPayResult result = engine.Calculate(UsEngineTestData.Input(employee, UsTestEditions.Load("2026-07"), 2000m, yearToDate: ytd));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:WI");
        Assert.Equal(88.07m, state.Employee);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:WI");
        Assert.Equal(500m, sui.TaxableWages);
        Assert.Equal(12.50m, sui.Employer);
        Assert.Equal(0m, sui.Employee);
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:WI"));
    }
}
