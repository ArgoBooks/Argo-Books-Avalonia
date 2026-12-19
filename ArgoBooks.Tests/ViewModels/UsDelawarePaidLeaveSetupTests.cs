using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Tests.Services.Payroll.Us;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Delaware Paid Leave on the Payroll setup window: its rate is the whole 0.8% contribution, and employees' part of up to half comes out of it.</summary>
public class UsDelawarePaidLeaveSetupTests : ModalViewModelTestBase
{
    private static readonly DateTime EditionStart = new(2026, 7, 1);

    private static UsPayrollRateService Rates(params UsStateRates[] more) =>
        UsTestPayroll.Rates(UsTestPayroll.Edition("2026-07", [UsTestEditions.Load().StateFor("DE", EditionStart)!, .. more]));

    private UsPayrollSetupModalViewModel Opened(UsPayrollRateService rates, int employees, string state = "DE")
    {
        Company.Settings.Company.Country = "United States";
        Company.Employees.AddRange(Enumerable.Range(1, employees)
            .Select(i => new Employee { Id = $"EMP-{i:000}", Name = $"Worker {i}", Province = state }));
        var vm = new UsPayrollSetupModalViewModel(UsTestPayroll.Areas(), rates);
        vm.Open();
        return vm;
    }

    private static UsProgramSetupRow Program(UsPayrollSetupModalViewModel vm, string state) =>
        Assert.Single(vm.StateRows.Single(r => r.State == state).Programs);

    [Fact]
    public void DelawaresRateBoxAsksForTheWholeContribution()
    {
        UsProgramSetupRow leave = Program(Opened(Rates(), 10), "DE");

        Assert.True(leave.ShowRate);
        Assert.True(leave.ShowShare);
        Assert.Equal("Total contribution rate %", leave.RatePlaceholder);
        Assert.Equal("The whole contribution. Employees can pay up to 50% of it.", leave.RateNote);
        Assert.True(leave.HasRateNote);
    }

    [Fact]
    public void ARateTheEmployerPaysAloneKeepsTheEmployerRateBox()
    {
        var texas = UsEngineTestData.State("TX", hasIncomeTax: false);
        texas.Programs = [new UsProgramRates { Code = "UOA", Name = "Texas unemployment obligation assessment", EmployerRateByCompany = true }];

        UsProgramSetupRow assessment = Program(Opened(Rates(texas), 1, "TX"), "TX");

        Assert.Equal("Your employer rate %", assessment.RatePlaceholder);
        Assert.False(assessment.HasRateNote);
    }

    [Fact]
    public void AnOwnerEnteringDelawaresRateCollectsTheWholeContribution()
    {
        // Ten employees, so the state's 0.8% applies: 1,000 of wages owes 8.00 in all, half of it from the employee.
        var vm = Opened(Rates(), 10);
        UsProgramSetupRow leave = Program(vm, "DE");
        leave.Rate = "0.8";
        leave.Share = "50";
        vm.SaveCommand.Execute(null);

        UsPayResult result = new UsPayrollEngine().Calculate(UsEngineTestData.Input(UsEngineTestData.Employee("DE"), UsTestEditions.Load(), 1000m,
            setup: Company.Settings.Company.UsPayroll, employeeCount: 10));

        UsTaxLine line = Assert.Single(result.Taxes, t => t.Code == "program:DE:paid-leave");
        Assert.Equal(8.00m, line.Employee + line.Employer);
        Assert.Equal(4.00m, line.Employee);
    }
}
