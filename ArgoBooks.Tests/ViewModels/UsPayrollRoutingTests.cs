using System.Reflection;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Services;
using ArgoBooks.Tests.Services.Payroll.Us;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class UsPayrollRoutingTests : ModalViewModelTestBase
{
    private static readonly FieldInfo AppShellField =
        typeof(App).GetField("_appShellViewModel", BindingFlags.NonPublic | BindingFlags.Static)!;

    private static T WithShell<T>(Func<AppShellViewModel, T> run)
    {
        var shell = new AppShellViewModel();
        AppShellField.SetValue(null, shell);
        try
        {
            return run(shell);
        }
        finally
        {
            AppShellField.SetValue(null, null);
        }
    }

    [Fact]
    public void CanadianCompanyStillGetsCanadianScreens()
    {
        Company.Settings.Company.Country = "Canada";

        WithShell(shell =>
        {
            var page = new EmployeesPageViewModel { HasPayroll = true };
            page.AddEmployeeCommand.Execute(null);
            Assert.True(shell.PayrollModalsViewModel.IsEmployeeModalOpen);
            Assert.False(shell.UsEmployeeModalViewModel.IsOpen);
            Assert.Equal("Province", page.ProvinceLabel);
            Assert.False(page.IsUnitedStates);

            var runs = new PayRunsPageViewModel();
            Assert.False(runs.IsUnitedStates);
            Assert.Equal("Unlock Canadian Payroll", runs.UnlockTitle);
            return 0;
        });
    }

    [Fact]
    public void UsCompanyOpensUsForm()
    {
        // The window fills in at once on read tables, so nothing it starts outlives the test.
        UsPayrollRateService.Shared.GetAll();
        Company.Settings.Company.Country = "United States";

        WithShell(shell =>
        {
            var page = new EmployeesPageViewModel { HasPayroll = true };
            page.AddEmployeeCommand.Execute(null);
            Assert.True(shell.UsEmployeeModalViewModel.IsOpen);
            Assert.False(shell.PayrollModalsViewModel.IsEmployeeModalOpen);
            Assert.Equal("State", page.ProvinceLabel);

            var runs = new PayRunsPageViewModel();
            Assert.True(runs.IsUnitedStates);
            Assert.Equal("Unlock Payroll", runs.UnlockTitle);
            return 0;
        });
    }

    [Fact]
    public void SavingAUsEmployeeAndUndoingItReloadTheEmployeesPage()
    {
        // The window fills in at once on read tables, so nothing it starts outlives the test.
        UsPayrollRateService.Shared.GetAll();
        Company.Settings.Company.Country = "United States";

        WithShell(shell =>
        {
            var page = new EmployeesPageViewModel { HasPayroll = true };
            var form = shell.UsEmployeeModalViewModel;
            form.OpenAdd();
            form.Name = "Dana Smith";
            form.PayRate = "52000";
            form.WorkState = "TX";
            form.SaveCommand.Execute(null);

            Assert.Equal("Dana Smith", Assert.Single(page.Employees).Name);
            Assert.Equal(1, page.ActiveCount);

            Undo();
            Assert.Empty(page.Employees);
            Assert.Equal(0, page.ActiveCount);
            page.Cleanup();
            return 0;
        });
    }

    private static readonly LanguageChangedEventArgs ToFrench = new("English", "French", "en", "fr");

    private sealed class EmployeesPage : EmployeesPageViewModel
    {
        public void ChangeLanguage() => OnLanguageChanged(null, ToFrench);
    }

    private sealed class PayRunsPage : PayRunsPageViewModel
    {
        public void ChangeLanguage() => OnLanguageChanged(null, ToFrench);
    }

    [Fact]
    public void LanguageChangeRebuildsTheEmployeesPageText()
    {
        Company.Settings.Company.Country = "Canada";

        WithShell(_ =>
        {
            var page = new EmployeesPage();
            Company.Settings.Company.Country = "United States";
            var changed = new List<string?>();
            page.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

            page.ChangeLanguage();

            Assert.Contains(nameof(EmployeesPageViewModel.ProvinceLabel), changed);
            Assert.Contains(nameof(EmployeesPageViewModel.EmptyMessage), changed);
            page.Cleanup();
            return 0;
        });
    }

    [Fact]
    public void LanguageChangeRebuildsThePayRunsPageText()
    {
        Company.Settings.Company.Country = "Canada";

        WithShell(_ =>
        {
            var page = new PayRunsPage();
            Company.Settings.Company.Country = "United States";
            var changed = new List<string?>();
            page.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

            page.ChangeLanguage();

            Assert.Contains(nameof(PayRunsPageViewModel.EmptyMessage), changed);
            Assert.Contains(nameof(PayRunsPageViewModel.RecordRemittanceTip), changed);
            Assert.Contains(nameof(PayRunsPageViewModel.YearEndTip), changed);
            Assert.Contains(nameof(PayRunsPageViewModel.UnlockTitle), changed);
            page.Cleanup();
            return 0;
        });
    }

    [Fact]
    public void UsCompanyHasNoRecordOfEmployment()
    {
        Company.Settings.Company.Country = "United States";
        var employee = new Employee
        {
            Id = "EMP-001", Name = "Pat Lee", Province = "OH", PayType = PayType.Salary, PayRate = 52_000m,
            PayFrequency = PayFrequency.Biweekly, Us = new UsEmployee(),
        };
        Company.Employees.Add(employee);

        WithShell(shell =>
        {
            var page = new EmployeesPageViewModel { HasPayroll = true };

            page.RecordOfEmploymentCommand.Execute(EmployeeDisplayItem.From(employee, employee.Province));

            Assert.True(page.IsUnitedStates);
            Assert.False(shell.PayrollModalsViewModel.Roe.IsOpen);
            return 0;
        });
    }

    private const string RunEin = "12-3456789";

    private static UsPayrollRateService NoNewEmployerRate() =>
        UsTestPayroll.Rates(UsTestPayroll.Edition("2026-07", new UsStateRates { State = "PA", Name = "Pennsylvania", HasIncomeTax = true }));

    private static UsPayrollRateService WithNewEmployerRate()
    {
        var pa = new UsStateRates { State = "PA", Name = "Pennsylvania", HasIncomeTax = true };
        pa.Unemployment.NewEmployerRate = 0.03m;
        return UsTestPayroll.Rates(UsTestPayroll.Edition("2026-07", pa));
    }

    /// <summary>Presses Run payroll on a premium Pay runs page and reports which window opened.</summary>
    private (bool Setup, bool Run) PressRunPayroll(UsPayrollRateService rates)
    {
        // Loaded up front, as the page starts it when it opens, so the button decides at once.
        rates.GetAll();
        return WithShell(shell =>
        {
            var page = new PayRunsPageViewModel { Rates = rates, HasPayroll = true };
            page.RunPayrollCommand.Execute(null);
            return (shell.UsPayrollSetupModalViewModel.IsOpen, shell.PayRunModalsViewModel.IsRunModalOpen);
        });
    }

    private void AddPennsylvaniaEmployee() =>
        Company.Employees.Add(new Employee { Id = "EMP-001", Name = "Dana Smith", Province = "PA" });

    [Fact]
    public void UsRunWithNoEinOpensSetupNotTheRunWindow()
    {
        Company.Settings.Company.Country = "United States";
        Company.Settings.Company.UsPayroll = new UsPayrollSetup { States = [new UsStateAccount { State = "PA", UnemploymentRate = 0.03m }] };
        AddPennsylvaniaEmployee();

        Assert.Equal((true, false), PressRunPayroll(WithNewEmployerRate()));
    }

    [Fact]
    public void UsRunWithNoStateRateAndNoNewEmployerRateOpensSetup()
    {
        Company.Settings.Company.Country = "United States";
        Company.Settings.Company.Ein = RunEin;
        AddPennsylvaniaEmployee();

        Assert.Equal((true, false), PressRunPayroll(NoNewEmployerRate()));
    }

    [Fact]
    public void UsRunWithEinAndASavedRateOpensTheRunWindow()
    {
        Company.Settings.Company.Country = "United States";
        Company.Settings.Company.Ein = RunEin;
        Company.Settings.Company.UsPayroll = new UsPayrollSetup { States = [new UsStateAccount { State = "PA", UnemploymentRate = 0.03m }] };
        AddPennsylvaniaEmployee();

        Assert.Equal((false, true), PressRunPayroll(NoNewEmployerRate()));
    }

    [Fact]
    public void UsRunWithEinAndTheEditionsNewEmployerRateOpensTheRunWindow()
    {
        Company.Settings.Company.Country = "United States";
        Company.Settings.Company.Ein = RunEin;
        AddPennsylvaniaEmployee();

        Assert.Equal((false, true), PressRunPayroll(WithNewEmployerRate()));
    }

    [Fact]
    public void CanadianRunWithNoEinStillOpensTheRunWindow()
    {
        Company.Settings.Company.Country = "Canada";
        AddPennsylvaniaEmployee();

        Assert.Equal((false, true), PressRunPayroll(NoNewEmployerRate()));
    }

    [Fact]
    public void SetupListsMissingUnemploymentRate()
    {
        Company.Settings.Company.Country = "United States";
        Company.Employees.Add(new Employee { Id = "EMP-001", Name = "Dana Smith", Province = "PA" });

        // An edition that gives the state no new employer rate leaves the rate blank for the owner to fill in.
        var rates = UsTestPayroll.Rates(UsTestPayroll.Edition("2026-07", new UsStateRates { State = "PA", Name = "Pennsylvania", HasIncomeTax = true }));
        var vm = new UsPayrollSetupModalViewModel(rates: rates);
        vm.Open();

        Assert.Contains("Pennsylvania unemployment rate", vm.MissingForPayRun);
        Assert.Single(vm.StateRows);
    }
}
