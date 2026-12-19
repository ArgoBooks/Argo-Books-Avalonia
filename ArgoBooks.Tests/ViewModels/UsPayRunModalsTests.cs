using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Services;
using ArgoBooks.Tests.Services.Payroll.Us;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class UsPayRunModalsTests : ModalViewModelTestBase
{
    private static PayRunModalsViewModel Opened(UsPayrollRateService? rates = null, IUsPayrollCalculator? calculator = null)
    {
        var vm = new PayRunModalsViewModel(rates ?? UsTestPayroll.Rates(), calculator ?? UsTestPayroll.Engine());
        vm.OpenRunModal();
        vm.PayDate = new DateTimeOffset(new DateTime(2026, 8, 14));
        vm.PeriodStart = new DateTimeOffset(new DateTime(2026, 8, 1));
        vm.PeriodEnd = new DateTimeOffset(new DateTime(2026, 8, 14));
        return vm;
    }

    private static PayRunModalsViewModel OnStepTwo()
    {
        var vm = Opened();
        vm.NextCommand.Execute(null);
        return vm;
    }

    private void UsCompany()
    {
        Company.Settings.Company.Country = "United States";
        Company.Settings.Localization.Currency = "USD";
        Company.Employees.Add(new Employee
        {
            Id = "EMP-001", Name = "Pat Lee", Province = "PA", PayType = PayType.Salary, PayRate = 52_000m,
            PayFrequency = PayFrequency.Biweekly,
            Us = new UsEmployee
            {
                HomeLocalAreaIds = ["PA-510101"],
                Deductions = [new UsDeduction { Kind = UsDeductionKind.Traditional401k, Amount = 50m }],
            },
        });
        Company.Employees.Add(new Employee
        {
            Id = "EMP-002", Name = "Hal Ng", Province = "TX", PayType = PayType.Hourly, PayRate = 20m,
            PayFrequency = PayFrequency.Biweekly,
            Us = new UsEmployee { SickLeave = new UsSickLeave { Mode = UsSickAccrual.PerPayPeriod, HoursEarned = 1m } },
        });
    }

    [Fact]
    public void UsReviewRowListsTaxes()
    {
        UsCompany();
        var vm = OnStepTwo();
        Assert.Equal(2, vm.Step);
        Assert.True(vm.IsUnitedStates);

        vm.NextCommand.Execute(null);

        var row = vm.ReviewRows.First(r => r.EmployeeName == "Pat Lee");
        Assert.True(row.IsUnitedStates);
        Assert.Contains(row.UsLines, l => l.Name == "Philadelphia");
        Assert.Contains(row.UsLines, l => l.Name == "401(k)");
        Assert.Equal($"Using US payroll tables effective {new DateTime(2026, 7, 1):d MMMM yyyy}.", vm.RateEditionNote);
    }

    [Fact]
    public void SickAndOvertimeColumnsFollowEmployee()
    {
        UsCompany();
        var vm = OnStepTwo();

        var salaried = vm.AmountRows.Single(r => r.EmployeeId == "EMP-001");
        var hourly = vm.AmountRows.Single(r => r.EmployeeId == "EMP-002");
        Assert.False(salaried.ShowOvertime);
        Assert.False(salaried.ShowSick);
        Assert.True(hourly.ShowOvertime);
        Assert.True(hourly.ShowSick);

        hourly.Hours = "80";
        hourly.OvertimeHours = "5";
        Assert.Equal(ArgoBooks.Services.CurrencyService.Format(1750m), hourly.GrossDisplay);
    }

    [Fact]
    public void SalariedSickHoursShowWhenTrackedAndLeaveGrossAlone()
    {
        UsCompany();
        Company.Employees[0].Us!.SickLeave = new UsSickLeave { Mode = UsSickAccrual.PerPayPeriod, HoursEarned = 2m };
        var vm = OnStepTwo();

        var salaried = vm.AmountRows.Single(r => r.EmployeeId == "EMP-001");
        Assert.True(salaried.ShowSick);
        Assert.False(salaried.ShowOvertime);

        var gross = salaried.GrossDisplay;
        salaried.SickHours = "8";
        Assert.Equal(gross, salaried.GrossDisplay);
    }

    [Fact]
    public void TotalToRemitIsWhatTheAgenciesAreOwed()
    {
        UsCompany();
        var vm = OnStepTwo();
        vm.NextCommand.Execute(null);
        var (toRemit, withheld, share) = (vm.TotalRemittance, vm.TotalWithheld, vm.TotalEmployerShare);

        vm.NextCommand.Execute(null);

        var run = Assert.Single(Company.PayRuns);
        var owed = UsRemittances.Owed(Company, run.PayDate).Sum(o => o.Amount);
        var employerTaxes = run.Lines.SelectMany(l => l.Us!.Taxes).Sum(t => t.Employer);
        Assert.Equal(CurrencyService.Format(owed), toRemit);
        Assert.Equal(CurrencyService.Format(owed - employerTaxes), withheld);
        Assert.Equal(CurrencyService.Format(employerTaxes), share);
    }

    [Fact]
    public void TheReviewShowsNoSampleNote()
    {
        UsCompany();
        var vm = OnStepTwo();
        vm.NextCommand.Execute(null);

        Assert.Equal(3, vm.Step);
        Assert.Empty(vm.Warnings);
        Assert.False(vm.HasWarnings);
    }

    [Fact]
    public void AnEmployeeTheTablesCannotPayStopsTheRunAndIsNamed()
    {
        UsCompany();
        Company.Employees.Add(new Employee
        {
            Id = "EMP-003", Name = "Nia Park", Province = "NJ", PayType = PayType.Salary, PayRate = 52_000m,
            PayFrequency = PayFrequency.Biweekly, Address = new Address { State = "NJ" }, Us = new UsEmployee(),
        });
        var vm = Opened();

        vm.NextCommand.Execute(null);

        Assert.Equal(1, vm.Step);
        Assert.Equal("US payroll can't be worked out yet for Nia Park, since New Jersey isn't in the US payroll tables for 14 August 2026. "
                     + "Leave them out of this run, or check back after the rates are updated.", vm.BlockingError);

        vm.SelectableEmployees.Single(e => e.Id == "EMP-003").IsSelected = false;
        vm.NextCommand.Execute(null);
        Assert.Equal(2, vm.Step);
    }

    [Fact]
    public void AnEmployeeWhoseAreaChangedIsAskedToPickAgain()
    {
        UsCompany();
        Company.Employees[0].Us!.HomeLocalAreaIds = ["PA-GONE"];
        var vm = Opened();

        vm.NextCommand.Execute(null);

        Assert.Equal(1, vm.Step);
        Assert.Equal("The local tax area PA-GONE for Pat Lee has changed. Pick their local tax again on the Employees page, "
                     + "or leave them out of this run.", vm.BlockingError);
    }

    [Fact]
    public void AnEmployeeWithNoWorkStateIsSentToTheEmployeesPage()
    {
        UsCompany();
        Company.Employees[1].Province = string.Empty;
        var vm = Opened();

        vm.NextCommand.Execute(null);

        Assert.Equal(1, vm.Step);
        Assert.Equal("Hal Ng has no work state. Add one on the Employees page, or leave them out of this run.", vm.BlockingError);
    }

    [Fact]
    public void AnEmployeeWorkingOutsideTheUsIsSentToTheEmployeesPage()
    {
        UsCompany();
        Company.Employees[1].Province = "ON";
        var vm = Opened();

        vm.NextCommand.Execute(null);

        Assert.Equal(1, vm.Step);
        Assert.Equal("Hal Ng works in ON, which isn't a US state. Correct their work state on the Employees page, "
                     + "or leave them out of this run.", vm.BlockingError);
    }

    [Fact]
    public void APayDateNoEditionCoversSaysSoAndChecksForAnUpdate()
    {
        UsCompany();
        var vm = Opened(UsTestPayroll.Rates(UsTestPayroll.Edition("2026-07")));

        vm.PayDate = new DateTimeOffset(new DateTime(2026, 6, 30));

        Assert.Equal(string.Empty, vm.RateEditionNote);
        Assert.Equal($"No US payroll tables are loaded for {new DateTime(2026, 6, 30):d MMMM yyyy}. Checking for an update.", vm.BlockingError);
    }

    [Fact]
    public void AnAmountTheEngineRefusesStopsTheRunUntilItWorksOut()
    {
        UsCompany();
        var vm = Opened(calculator: new BonusRefusingCalculator());
        vm.NextCommand.Execute(null);
        PayRunAmountRow pat = vm.AmountRows.Single(r => r.EmployeeId == "EMP-001");

        pat.Bonus = "500";

        Assert.Equal("US payroll can't be worked out yet for Pat Lee (Pennsylvania can't work out bonuses yet). "
                     + "Leave them out of this run, or check back after an update.", vm.AmountsError);
        Assert.False(vm.CanGoNext);
        Assert.All(vm.AmountRows, r => Assert.Equal(string.Empty, r.GrossDisplay));
        Assert.Equal(string.Empty, vm.TotalGross);
        vm.NextCommand.Execute(null);
        Assert.Equal(2, vm.Step);

        pat.Bonus = string.Empty;

        Assert.Equal(string.Empty, vm.AmountsError);
        Assert.True(vm.CanGoNext);

        // 52,000 a year paid every two weeks: 52,000 / 26 = 2,000.
        Assert.Equal(CurrencyService.Format(2000m), pat.GrossDisplay);
        vm.NextCommand.Execute(null);
        Assert.Equal(3, vm.Step);
    }

    [Fact]
    public void GoingBackFromRefusedAmountsLeavesTheFirstStepFree()
    {
        UsCompany();
        var vm = Opened(calculator: new BonusRefusingCalculator());
        vm.NextCommand.Execute(null);
        vm.AmountRows.Single(r => r.EmployeeId == "EMP-001").Bonus = "500";
        Assert.False(vm.CanGoNext);

        vm.BackCommand.Execute(null);

        Assert.Equal(1, vm.Step);
        Assert.True(vm.CanGoNext);

        // The typed bonus comes back with the amounts, so the refusal does too.
        vm.NextCommand.Execute(null);
        Assert.Equal(2, vm.Step);
        Assert.StartsWith("US payroll can't be worked out yet for Pat Lee", vm.AmountsError);
        Assert.False(vm.CanGoNext);
    }

    [Fact]
    public void TheEarlierPayReminderAsksForThePayTheW2sNeed()
    {
        UsCompany();
        Company.Employees[0].StartDate = new DateTime(2025, 3, 1);
        var vm = OnStepTwo();

        vm.NextCommand.Execute(null);

        Assert.Equal(["Pat Lee could have been paid earlier this year. If they were, enter that pay under Earlier this year so limits and W-2s are right."],
            vm.Warnings);
    }

    [Fact]
    public void CanadianCompanyIsNotUs()
    {
        Company.Settings.Company.Country = "Canada";
        Assert.False(new PayRunModalsViewModel().IsUnitedStates);
    }
}
