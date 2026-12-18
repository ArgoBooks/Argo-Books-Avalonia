using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class UsPayRunModalsTests : ModalViewModelTestBase
{
    private static PayRunModalsViewModel OnStepTwo()
    {
        var vm = new PayRunModalsViewModel();
        vm.OpenRunModal();
        vm.PayDate = new DateTimeOffset(new DateTime(2026, 8, 14));
        vm.PeriodStart = new DateTimeOffset(new DateTime(2026, 8, 1));
        vm.PeriodEnd = new DateTimeOffset(new DateTime(2026, 8, 14));
        vm.NextCommand.Execute(null);
        return vm;
    }

    private void UsCompany()
    {
        Company.Settings.Company.Country = "United States";
        Company.Settings.Localization.Currency = "USD";
        PayrollPreview.Enabled = true;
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
        Assert.Equal(string.Empty, vm.RateEditionNote);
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
    public void EveryUsWindowShowsTheSharedSampleNote()
    {
        UsCompany();
        var vm = OnStepTwo();
        vm.NextCommand.Execute(null);

        Assert.Equal(UsSample.Note, vm.Warnings[0]);
        Assert.Equal(UsSample.Note, new UsRemittanceModalViewModel().SampleFiguresNote);
        Assert.Equal(UsSample.Note, new UsYearEndModalViewModel().SampleFiguresNote);
    }

    [Fact]
    public void CanadianCompanyIsNotUs()
    {
        Company.Settings.Company.Country = "Canada";
        PayrollPreview.Enabled = true;
        Assert.False(new PayRunModalsViewModel().IsUnitedStates);
    }
}
