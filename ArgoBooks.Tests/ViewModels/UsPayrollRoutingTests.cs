using System.Reflection;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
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
        bool before = PayrollPreview.Enabled;
        var shell = new AppShellViewModel();
        AppShellField.SetValue(null, shell);
        try
        {
            return run(shell);
        }
        finally
        {
            AppShellField.SetValue(null, null);
            PayrollPreview.Enabled = before;
        }
    }

    [Fact]
    public void CanadianCompanyStillGetsCanadianScreens()
    {
        Company.Settings.Company.Country = "Canada";
        PayrollPreview.Enabled = true;

        WithShell(shell =>
        {
            var page = new EmployeesPageViewModel();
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
    public void PreviewOffHidesUsScreens()
    {
        Company.Settings.Company.Country = "United States";
        PayrollPreview.Enabled = false;

        WithShell(shell =>
        {
            var page = new EmployeesPageViewModel();
            page.AddEmployeeCommand.Execute(null);
            Assert.True(shell.PayrollModalsViewModel.IsEmployeeModalOpen);
            Assert.False(shell.UsEmployeeModalViewModel.IsOpen);
            Assert.False(new PayRunsPageViewModel().IsUnitedStates);
            return 0;
        });
    }

    [Fact]
    public void UsCompanyOpensUsForm()
    {
        Company.Settings.Company.Country = "United States";
        PayrollPreview.Enabled = true;

        WithShell(shell =>
        {
            var page = new EmployeesPageViewModel();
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
        PayrollPreview.Enabled = true;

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
        PayrollPreview.Enabled = true;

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
        PayrollPreview.Enabled = true;
        var employee = new Employee
        {
            Id = "EMP-001", Name = "Pat Lee", Province = "OH", PayType = PayType.Salary, PayRate = 52_000m,
            PayFrequency = PayFrequency.Biweekly, Us = new UsEmployee(),
        };
        Company.Employees.Add(employee);

        WithShell(shell =>
        {
            var page = new EmployeesPageViewModel();

            page.RecordOfEmploymentCommand.Execute(EmployeeDisplayItem.From(employee));

            Assert.True(page.IsUnitedStates);
            Assert.False(shell.PayrollModalsViewModel.Roe.IsOpen);
            return 0;
        });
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
