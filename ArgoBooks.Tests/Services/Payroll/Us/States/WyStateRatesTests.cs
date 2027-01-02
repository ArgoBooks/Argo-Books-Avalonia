using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Wyoming has no wage income tax; figures are from the DWS Unemployment Insurance pages (2026), and every expected value is hand arithmetic.
public class WyStateRatesTests
{
    [Fact]
    public void StateFile_HoldsPublishedFigures()
    {
        UsStateRates state = UsTestEditions.Load("2026-07").StateFor("WY", PayDate)!;
        Assert.False(state.HasIncomeTax);
        Assert.Equal("sui:WY", state.UnemploymentAgency.Id);
        // DWS taxable wage base page: 2026 is 33,800.
        Assert.Equal(33800m, state.Unemployment.WageBase);
        // DWS tax rates page: a new employer's rate is set per industry, so the owner enters it.
        Assert.Equal(0m, state.Unemployment.NewEmployerRate);
        Assert.Equal(0m, state.Unemployment.EmployeeRate);
        // DWS due dates page: Q1 Apr 30, Q2 Jul 31, Q3 Oct 31, Q4 Jan 31 are the last day of the month after the quarter.
        Assert.Equal("lastDayOfMonthAfterQuarter", state.Unemployment.Due.Rule);
        // OCSE matrix: within 20 days of hire.
        Assert.Equal(20, state.NewHire.Days);
        Assert.Empty(state.Programs);
        Assert.Empty(state.Reciprocity);
        Assert.NotEmpty(state.Sources);
    }

    [Fact]
    public void Edition2027_UsesPublished2027WageBase_AndIsCarriedForward()
    {
        // DWS taxable wage base page: 2027 is 34,900.
        UsStateRates state = UsTestEditions.Load("2027-01").StateFor("WY", new DateTime(2027, 1, 15))!;
        Assert.True(state.CarriedForward);
        Assert.Equal(34900m, state.Unemployment.WageBase);
        Assert.Equal(0m, state.Unemployment.NewEmployerRate);
    }

    [Fact]
    public void Engine_WyomingPay_ShowsUnemploymentOnWageBase_AndNoStateOrProgramLines()
    {
        // Owner-entered rate 2.5%; 2,000 biweekly with 32,800 of the 33,800 base used earlier: taxable 1,000, sui employer 1,000 x 0.025 = 25.00.
        // Social Security 2,000 x 6.2% = 124.00; Medicare 2,000 x 1.45% = 29.00; FUTA 2,000 x 0.6% = 12.00.
        Employee employee = Employee("WY");
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:WY", TaxableWages = 32800m, Withheld = 0m }],
        };
        var data = new ArgoBooks.Core.Data.CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, PayDate, null);

        UsPayResult result = new UsPayrollEngine().Calculate(Input(employee, UsTestEditions.Load("2026-07"), 2000m, yearToDate: ytd, setup: new UsPayrollSetup { States = [new UsStateAccount { State = "WY", UnemploymentRate = 0.025m }] }));

        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:WY");
        Assert.Equal(1000m, sui.TaxableWages);
        Assert.Equal(25.00m, sui.Employer);
        Assert.Equal(0m, sui.Employee);
        Assert.Equal(124.00m, Assert.Single(result.Taxes, t => t.Code == "social-security").Employee);
        Assert.Equal(29.00m, Assert.Single(result.Taxes, t => t.Code == "medicare").Employee);
        Assert.Equal(12.00m, Assert.Single(result.Taxes, t => t.Code == "futa").Employer);
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("state:", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:", StringComparison.Ordinal));
    }
}
