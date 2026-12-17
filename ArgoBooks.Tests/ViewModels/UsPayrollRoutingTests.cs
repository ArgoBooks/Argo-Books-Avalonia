using System.Reflection;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Payroll.Us;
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

    [Fact]
    public void SetupListsMissingUnemploymentRate()
    {
        Company.Settings.Company.Country = "United States";
        Company.Employees.Add(new Employee { Id = "EMP-001", Name = "Dana Smith", Province = "PA" });

        var vm = new UsPayrollSetupModalViewModel();
        vm.Open();

        Assert.Contains("Pennsylvania unemployment rate", vm.MissingForPayRun);
        Assert.Single(vm.StateRows);
    }
}
