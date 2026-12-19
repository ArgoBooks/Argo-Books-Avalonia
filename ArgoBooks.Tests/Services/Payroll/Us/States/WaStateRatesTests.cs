using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Washington has no wage income tax; every expected value is hand arithmetic on the published rates in the state file's sources.
public class WaStateRatesTests
{
    private static readonly DateTime Pay2027 = new(2027, 1, 15);

    private static UsPayrollEngine Engine() => new(new FakeStates());

    private static Employee Worker(UsEmployee? us = null) => Employee("WA", us: us);

    private static UsYearToDate Earlier(Employee employee, params (string Code, decimal Wages)[] taxes)
    {
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = taxes.Select(t => new UsTaxAmount { Code = t.Code, TaxableWages = t.Wages }).ToList(),
        };
        var data = new CompanyData();
        data.Employees.Add(employee);
        return UsYearToDate.For(data, employee, PayDate, null);
    }

    private static UsPayResult Run(Employee employee, decimal pay, UsYearToDate? ytd = null, int employees = 60,
        UsPayrollSetup? setup = null, string edition = "2026-07", DateTime? payDate = null) =>
        Engine().Calculate(new UsPayInput(employee, new UsPayAmounts(pay, 0m, 0m, 0m, 0m, 0m), payDate ?? PayDate, 26, setup,
            Core(edition), ytd ?? new UsYearToDate(), employees, 0m));

    private static UsPayrollRateTable Core(string edition) => UsTestEditions.Load(edition);

    private static UsTaxLine Tax(UsPayResult result, string code) => Assert.Single(result.Taxes, t => t.Code == code);

    [Fact]
    public void StateFile_2026_HoldsThePublishedFigures()
    {
        UsStateRates wa = Core("2026-07").StateFor("WA", PayDate)!;

        Assert.False(wa.HasIncomeTax);
        Assert.Equal(78200m, wa.Unemployment.WageBase);
        Assert.Equal(0m, wa.Unemployment.EmployeeRate);
        Assert.Equal(20, wa.NewHire.Days);
        Assert.Equal("lastDayOfMonthAfterQuarter", wa.Unemployment.Due.Rule);
        UsProgramRates pfml = Assert.Single(wa.Programs, p => p.Code == "PFML");
        // 1.13% total: 71.43% employee, 28.57% employer, up to the 184,500 Social Security cap, employer share from 50 employees.
        Assert.Equal(0.0113m, pfml.EmployeeRate + pfml.EmployerRate);
        Assert.Equal(184500m, pfml.WageBase);
        Assert.Equal(50, pfml.EmployerExemptUnder);
        UsProgramRates cares = Assert.Single(wa.Programs, p => p.Code == "WACARES");
        Assert.Equal(0.0058m, cares.EmployeeRate);
        Assert.Equal(0m, cares.EmployerRate);
        Assert.Null(cares.WageBase);
    }

    [Fact]
    public void StateFile_2027_HoldsThePublishedFigures()
    {
        UsStateRates wa = Core("2027-01").StateFor("WA", Pay2027)!;

        Assert.False(wa.CarriedForward);
        Assert.Equal(82000m, wa.Unemployment.WageBase);
        UsProgramRates pfml = Assert.Single(wa.Programs, p => p.Code == "PFML");
        // 1.2% total: 70.7% employee, 29.3% employer, up to the 192,300 Social Security cap.
        Assert.Equal(0.012m, pfml.EmployeeRate + pfml.EmployerRate);
        Assert.Equal(0.008484m, pfml.EmployeeRate);
        Assert.Equal(192300m, pfml.WageBase);
    }

    [Fact]
    public void Engine_EveryLineForAWashingtonPay_AndNoStateIncomeTax()
    {
        // Pay 3,000, 60 employees. SUI 3,000 x 1.5295% = 45.885 -> 45.89. PFML employee 3,000 x 0.807159% = 24.21477 -> 24.21;
        // employer 3,000 x 0.322841% = 9.68523 -> 9.69. WA Cares 3,000 x 0.58% = 17.40, employee only.
        UsPayResult result = Run(Worker(), 3000m);

        Assert.DoesNotContain(result.Taxes, t => t.Code == "state:WA");
        UsTaxLine sui = Tax(result, "sui:WA");
        Assert.Equal(45.89m, sui.Employer);
        Assert.Equal(0m, sui.Employee);
        Assert.Equal(3000m, sui.TaxableWages);
        UsTaxLine pfml = Tax(result, "program:WA:PFML");
        Assert.Equal(24.21m, pfml.Employee);
        Assert.Equal(9.69m, pfml.Employer);
        Assert.Equal("state:WA", pfml.AgencyId);
        UsTaxLine cares = Tax(result, "program:WA:WACARES");
        Assert.Equal(17.40m, cares.Employee);
        Assert.Equal(0m, cares.Employer);
    }

    [Fact]
    public void Unemployment_CrossingTheWageBase_ChargesOnlyThePartUnder()
    {
        // 78,200 - 77,700 = 500 taxable; 500 x 1.5295% = 7.6475 -> 7.65.
        Employee employee = Worker();
        UsTaxLine sui = Tax(Run(employee, 3000m, Earlier(employee, ("sui:WA", 77700m))), "sui:WA");

        Assert.Equal(500m, sui.TaxableWages);
        Assert.Equal(7.65m, sui.Employer);
    }

    [Fact]
    public void Unemployment_UsesTheRateTheOwnerEntered()
    {
        // 500 taxable x 2.00% assigned rate = 10.00.
        Employee employee = Worker();
        var setup = new UsPayrollSetup { States = [new UsStateAccount { State = "WA", UnemploymentRate = 0.02m }] };

        UsTaxLine sui = Tax(Run(employee, 3000m, Earlier(employee, ("sui:WA", 77700m)), setup: setup), "sui:WA");

        Assert.Equal(10.00m, sui.Employer);
    }

    [Fact]
    public void Pfml_CrossingTheSocialSecurityCap_ChargesOnlyThePartUnder()
    {
        // 184,500 - 184,000 = 500 taxable; employee 500 x 0.807159% = 4.035795 -> 4.04; employer 500 x 0.322841% = 1.614205 -> 1.61.
        // WA Cares has no cap: 3,000 x 0.58% = 17.40.
        Employee employee = Worker();
        UsPayResult result = Run(employee, 3000m, Earlier(employee, ("program:WA:PFML", 184000m)));

        UsTaxLine pfml = Tax(result, "program:WA:PFML");
        Assert.Equal(500m, pfml.TaxableWages);
        Assert.Equal(4.04m, pfml.Employee);
        Assert.Equal(1.61m, pfml.Employer);
        Assert.Equal(17.40m, Tax(result, "program:WA:WACARES").Employee);
    }

    [Fact]
    public void Pfml_SmallEmployer_PaysNoEmployerShare()
    {
        // 49 employees: employer share waived; the employee share is still 24.21.
        UsTaxLine pfml = Tax(Run(Worker(), 3000m, employees: 49), "program:WA:PFML");

        Assert.Equal(24.21m, pfml.Employee);
        Assert.Equal(0m, pfml.Employer);
    }

    [Fact]
    public void Pfml_FiftyEmployees_PaysTheEmployerShare()
    {
        Assert.Equal(9.69m, Tax(Run(Worker(), 3000m, employees: 50), "program:WA:PFML").Employer);
    }

    [Fact]
    public void WaCares_ExemptEmployee_HasNoPremium()
    {
        UsPayResult result = Run(Worker(new UsEmployee { ProgramExemptions = ["WACARES"] }), 3000m);

        Assert.DoesNotContain(result.Taxes, t => t.Code == "program:WA:WACARES");
        Assert.Equal(24.21m, Tax(result, "program:WA:PFML").Employee);
    }

    [Fact]
    public void Engine_2027_UsesThe2027Rates()
    {
        // PFML employee 3,000 x 0.8484% = 25.452 -> 25.45; employer 3,000 x 0.3516% = 10.548 -> 10.55. WA Cares 17.40.
        // SUI with 81,800 earlier: 82,000 - 81,800 = 200 taxable x 1.5295% = 3.059 -> 3.06.
        Employee employee = Worker();
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2027,
            PaidThrough = new DateTime(2027, 1, 1),
            UsTaxes = [new UsTaxAmount { Code = "sui:WA", TaxableWages = 81800m }],
        };
        var data = new CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, Pay2027, null);

        UsPayResult result = Run(employee, 3000m, ytd, edition: "2027-01", payDate: Pay2027);

        UsTaxLine pfml = Tax(result, "program:WA:PFML");
        Assert.Equal(25.45m, pfml.Employee);
        Assert.Equal(10.55m, pfml.Employer);
        Assert.Equal(17.40m, Tax(result, "program:WA:WACARES").Employee);
        UsTaxLine sui = Tax(result, "sui:WA");
        Assert.Equal(200m, sui.TaxableWages);
        Assert.Equal(3.06m, sui.Employer);
    }
}
