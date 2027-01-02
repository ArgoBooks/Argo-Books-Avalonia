using System.Reflection;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class IndiaPayrollRoutingTests : ModalViewModelTestBase
{
    private static readonly FieldInfo AppShellField =
        typeof(App).GetField("_appShellViewModel", BindingFlags.NonPublic | BindingFlags.Static)!;

    private static void WithShell(Action<AppShellViewModel> run)
    {
        var shell = new AppShellViewModel();
        AppShellField.SetValue(null, shell);
        try
        {
            run(shell);
        }
        finally
        {
            AppShellField.SetValue(null, null);
        }
    }

    [Fact]
    public void AnIndianCompanyIsNotSentToTheCanadianOrUsEmployeeForm()
    {
        Company.Settings.Company.Country = "India";

        WithShell(shell =>
        {
            var page = new EmployeesPageViewModel { HasPayroll = true };
            page.AddEmployeeCommand.Execute(null);

            Assert.False(shell.PayrollModalsViewModel.IsEmployeeModalOpen);
            Assert.False(shell.UsEmployeeModalViewModel.IsOpen);
            Assert.True(shell.IndiaEmployeeModalViewModel.IsOpen);
            Assert.Equal(PayrollRegion.India, page.Region);
            Assert.True(page.IsIndia);
            Assert.False(page.IsCanada);
            Assert.False(page.IsUnitedStates);
            Assert.Equal("State", page.ProvinceLabel);
            page.Cleanup();
        });
    }

    [Fact]
    public void AnIndianCompanysPayRunsPageSpeaksOfIndianPayroll()
    {
        Company.Settings.Company.Country = "India";

        WithShell(_ =>
        {
            var runs = new PayRunsPageViewModel();

            Assert.True(runs.IsIndia);
            Assert.False(runs.IsCanada);
            Assert.Equal("Unlock Payroll", runs.UnlockTitle);
            Assert.Equal("Owed to government", runs.RemittanceYearLabel);
            Assert.Equal("Record payments", runs.RecordRemittanceText);
            Assert.Equal("The PF, ESI and TDS files and the yearly statements", runs.YearEndTip);
        });
    }

    [Fact]
    public void AnIndianCompanyDoesNotGetTheCanadianOrUsPayRunWindow()
    {
        Company.Settings.Company.Country = "India";

        WithShell(shell =>
        {
            shell.PayRunModalsViewModel.OpenRunModal();

            Assert.False(shell.PayRunModalsViewModel.IsRunModalOpen);
        });
    }

    [Fact]
    public void ACountryWithNoPayrollOfItsOwnStillGetsCanadianScreens()
    {
        Company.Settings.Company.Country = "Germany";

        WithShell(shell =>
        {
            var page = new EmployeesPageViewModel { HasPayroll = true };
            page.AddEmployeeCommand.Execute(null);

            Assert.True(shell.PayrollModalsViewModel.IsEmployeeModalOpen);
            Assert.True(page.IsCanada);
            Assert.Equal("Province", page.ProvinceLabel);
            page.Cleanup();
        });
    }
}
