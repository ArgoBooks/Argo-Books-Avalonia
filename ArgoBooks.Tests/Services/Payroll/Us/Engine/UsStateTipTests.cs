using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.Engine;

/// <summary>The states, programs and local taxes whose tip treatment differs from plain wages, from the spec's tips research.</summary>
public class UsStateTipTests
{
    private static UsPayInput Tipped(Employee employee, UsPayrollRateTable rates, decimal basePay, decimal card = 0m, decimal cash = 0m,
        UsYearToDate? yearToDate = null) =>
        Input(employee, rates, basePay, yearToDate: yearToDate) with { Amounts = new UsPayAmounts(basePay, 0m, 0m, 0m, 0m, 0m, card, cash) };

    private static UsTaxLine Tax(UsPayResult result, string code) => Assert.Single(result.Taxes, t => t.Code == code);

    private static UsStateRates CashFlag(string code, bool flag = true)
    {
        UsStateRates state = State(code);
        state.CashTipsNotWithheld = flag;
        return state;
    }

    private static UsStateRates WithProgram(bool excludesTips) => new()
    {
        State = "WA",
        Name = "Washington",
        Unemployment = new UsUnemploymentRates { WageBase = 10000m, NewEmployerRate = 0.03m },
        Programs = [new UsProgramRates { Code = "test", Name = "Test program", EmployeeRate = 0.01m, ExcludesTips = excludesTips }],
    };

    private static UsLocalAreaRates Lst() => new()
    {
        Id = "PA-TEST-LST", State = "PA", Name = "Test LST", Kind = "lst", Family = "pa-lst",
        FlatAmount = 52m, FlatPer = "year", Threshold = 12000m, CollectorId = "PA-COL-TEST",
    };

    private static Employee LstEmployee()
    {
        var certificate = new UsStateForm();
        certificate.Fields["lstExempt"] = "true";
        return Employee("PA", us: new UsEmployee { WorkLocalAreaIds = ["PA-TEST-LST"], LocalForms = { ["PA"] = certificate } });
    }

    private static UsPayrollRateTable LstEdition()
    {
        UsPayrollRateTable rates = Edition(CashFlag("PA"));
        rates.LocalAreas.Add(Lst());
        rates.Collectors.Add(new UsCollector { Id = "PA-COL-TEST", Name = "Test collector" });
        return rates;
    }

    [Fact]
    public void CashTipsNotWithheldLeavesThemOutOfStateWithholding()
    {
        // The 50 cash tips stay out of the 600 the state withholds on, but are still state wages: 500 + 100 + 50 = 650.
        var fake = new FakeStateWithholding("PA", 0.03m);

        UsPayResult result = new UsPayrollEngine(new FakeStates(fake))
            .Calculate(Tipped(Employee("PA"), Edition(CashFlag("PA")), 500m, card: 100m, cash: 50m));

        Assert.Equal(600m, fake.Last!.Wages);
        UsTaxLine state = Tax(result, UsTaxCodes.State("PA"));
        Assert.Equal(650m, state.TaxableWages);
        Assert.Equal(150m, state.TipWages);
        Assert.Equal(18.00m, state.Employee);
    }

    [Fact]
    public void CashTipsWithheldWhereTheFlagIsOff()
    {
        var fake = new FakeStateWithholding("PA", 0.03m);

        UsPayResult result = new UsPayrollEngine(new FakeStates(fake))
            .Calculate(Tipped(Employee("PA"), Edition(CashFlag("PA", flag: false)), 500m, card: 100m, cash: 50m));

        Assert.Equal(650m, fake.Last!.Wages);
        Assert.Equal(650m, Tax(result, UsTaxCodes.State("PA")).TaxableWages);
    }

    [Fact]
    public void ProgramThatExcludesTipsChargesWagesOnly()
    {
        // RCW 50A.05.010 leaves tips out: 500 x 1% = 5.00.
        UsPayResult result = new UsPayrollEngine(new FakeStates())
            .Calculate(Tipped(Employee("WA"), Edition(WithProgram(excludesTips: true)), 500m, cash: 100m));

        UsTaxLine program = Tax(result, UsTaxCodes.Program("WA", "test"));
        Assert.Equal(500m, program.TaxableWages);
        Assert.Equal(5.00m, program.Employee);
        Assert.Equal(0m, program.TipWages);
    }

    [Fact]
    public void OtherProgramsChargeTips()
    {
        // 600 x 1% = 6.00.
        UsPayResult result = new UsPayrollEngine(new FakeStates())
            .Calculate(Tipped(Employee("WA"), Edition(WithProgram(excludesTips: false)), 500m, cash: 100m));

        UsTaxLine program = Tax(result, UsTaxCodes.Program("WA", "test"));
        Assert.Equal(600m, program.TaxableWages);
        Assert.Equal(6.00m, program.Employee);
    }

    [Fact]
    public void UnemploymentCountsTips()
    {
        UsPayResult result = new UsPayrollEngine(new FakeStates())
            .Calculate(Tipped(Employee("WA"), Edition(WithProgram(excludesTips: true)), 500m, cash: 100m));

        Assert.Equal(600m, Tax(result, UsTaxCodes.Unemployment("WA")).TaxableWages);
    }

    [Fact]
    public void LocalFollowsTheStateCashRule()
    {
        // The local tax leaves the 50 cash tips out as the state does: 600 x 1% = 6.00, on local wages of 650.
        UsPayrollRateTable rates = Edition(CashFlag("PA"));
        rates.LocalAreas.Add(new UsLocalAreaRates { Id = "PA-TEST", State = "PA", Name = "Test area", CollectorId = "PA-COL-TEST" });
        var local = new FakeLocalTax("PA", 0.01m);
        Employee employee = Employee("PA", us: new UsEmployee { WorkLocalAreaIds = ["PA-TEST"] });

        UsPayResult result = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("PA", 0m)), new FakeLocals(local))
            .Calculate(Tipped(employee, rates, 500m, card: 100m, cash: 50m));

        Assert.Equal(600m, local.Last!.Wages);
        UsTaxLine line = Tax(result, UsTaxCodes.Local("PA-TEST"));
        Assert.Equal(650m, line.TaxableWages);
        Assert.Equal(150m, line.TipWages);
        Assert.Equal(6.00m, line.Employee);
    }

    [Fact]
    public void LocalLstCountsTipsTowardTheThreshold()
    {
        // 11,900 + 50 + 100 = 12,050 reaches the 12,000 exemption limit, so the 14 shares due by 15 July are taken: 14 x 2.00 = 28.00.
        var ytd = new UsYearToDate { Gross = 11900m };

        UsPayResult result = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("PA", 0m)), new FakeLocals(new PaLocalTax()))
            .Calculate(Tipped(LstEmployee(), LstEdition(), 50m, cash: 100m, yearToDate: ytd));

        UsTaxLine lst = Tax(result, UsTaxCodes.Local("PA-TEST-LST"));
        Assert.Equal(28.00m, lst.Employee);
        Assert.Equal(150m, lst.TaxableWages);
    }

    [Fact]
    public void LstThresholdLeavesOutTipsTheMonthlyMinimumLeftUntaxed()
    {
        // June's 15 cash tips were never taxed, so the year counts 11,975 - 15 = 11,960, and 11,960 + 30 = 11,990 is under 12,000.
        Employee employee = LstEmployee();
        var data = new CompanyData();
        data.Employees.Add(employee);
        data.PayRuns.Add(new PayRun
        {
            Id = "PR-001",
            PayDate = new DateTime(2026, 6, 30),
            Status = PayRunStatus.Approved,
            Lines = [new PayRunLine { EmployeeId = employee.Id, GrossPay = 11975m, Us = new UsPayLine { CashTips = 15m } }],
        });

        UsPayResult result = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("PA", 0m)), new FakeLocals(new PaLocalTax()))
            .Calculate(Tipped(employee, LstEdition(), 30m, yearToDate: UsYearToDate.For(data, employee, PayDate, null)));

        Assert.DoesNotContain(result.Taxes, t => t.Code == UsTaxCodes.Local("PA-TEST-LST"));
    }
}
