using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Nevada has no wage income tax; figures are from the DETR Employment Security Division pages (2026 and 2027), and every expected value is hand arithmetic.
public class NvStateRatesTests
{
    [Fact]
    public void StateFile_HoldsPublishedFigures()
    {
        UsStateRates state = UsTestEditions.Load("2026-07").StateFor("NV", PayDate)!;
        Assert.False(state.HasIncomeTax);
        Assert.Equal("sui:NV", state.UnemploymentAgency.Id);
        // DETR: 2026 taxable wage base 43,700; new employer 2.95% plus the 0.05% Career Enhancement Program tax = 3.00%.
        Assert.Equal(43700m, state.Unemployment.WageBase);
        Assert.Equal(0.03m, state.Unemployment.NewEmployerRate);
        Assert.Equal(0m, state.Unemployment.EmployeeRate);
        // DETR: reports and tax are due the last day of the month after the quarter (April 30, July 31, October 31, January 31).
        Assert.Equal("lastDayOfMonthAfterQuarter", state.Unemployment.Due.Rule);
        Assert.Equal(20, state.NewHire.Days);
        Assert.Empty(state.Programs);
        Assert.Empty(state.Reciprocity);
        Assert.NotEmpty(state.Sources);
    }

    [Fact]
    public void Edition2027_HoldsThe2027WageBase_AndIsNotCarriedForward()
    {
        UsStateRates state = UsTestEditions.Load("2027-01").StateFor("NV", new DateTime(2027, 1, 15))!;
        Assert.False(state.CarriedForward);
        // DETR: taxable wage base for 2027 is 45,400; the 2027 rate-setting summary keeps new employers at 2.95%.
        Assert.Equal(45400m, state.Unemployment.WageBase);
        Assert.Equal(0.03m, state.Unemployment.NewEmployerRate);
    }

    [Fact]
    public void Engine_NevadaPay_ShowsUnemploymentCrossingTheWageBase_AndNoStateOrProgramLines()
    {
        // Wages 2,000 biweekly, 42,700 of the 43,700 base used earlier: sui employer (43,700 - 42,700) x 0.03 = 30.00.
        // Social Security 2,000 x 6.2% = 124.00; Medicare 2,000 x 1.45% = 29.00; FUTA 2,000 x 0.6% = 12.00.
        Employee employee = Employee("NV");
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:NV", TaxableWages = 42700m, Withheld = 0m }],
        };
        var data = new ArgoBooks.Core.Data.CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, PayDate, null);

        UsPayResult result = new UsPayrollEngine().Calculate(Input(employee, UsTestEditions.Load("2026-07"), 2000m, yearToDate: ytd));

        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:NV");
        Assert.Equal(1000m, sui.TaxableWages);
        Assert.Equal(30.00m, sui.Employer);
        Assert.Equal(0m, sui.Employee);
        Assert.Equal(124.00m, Assert.Single(result.Taxes, t => t.Code == "social-security").Employee);
        Assert.Equal(29.00m, Assert.Single(result.Taxes, t => t.Code == "medicare").Employee);
        Assert.Equal(12.00m, Assert.Single(result.Taxes, t => t.Code == "futa").Employer);
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("state:", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:", StringComparison.Ordinal));
    }
}
