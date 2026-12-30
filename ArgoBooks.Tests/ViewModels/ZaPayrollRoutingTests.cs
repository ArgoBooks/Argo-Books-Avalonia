using System.Reflection;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using ArgoBooks.Tests.Services.Payroll;
using ArgoBooks.Tests.Services.Payroll.Za;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>With South African payroll released, a South African company's payroll pages open the South African windows on the hub, and only new payroll needs the payroll plan.</summary>
[Collection("ModalViewModels")]
public class ZaPayrollRoutingTests : ModalViewModelTestBase
{
    private static readonly FieldInfo AppShellField =
        typeof(App).GetField("_appShellViewModel", BindingFlags.NonPublic | BindingFlags.Static)!;

    private static CompanyData Bakery()
    {
        CompanyData data = ZaSampleStaff.Company();
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(data));
        return data;
    }

    // The windows read the shared editions, so reading them first lets each window open at once rather than after a background load.
    private static async Task WithShell(bool payrollPlan, Func<AppShellViewModel, Task> run)
    {
        await ZaPayrollRateService.Shared.LoadAsync();
        var shell = new AppShellViewModel();
        shell.SidebarViewModel.Plan = payrollPlan ? PlanTier.PremiumPayroll : PlanTier.Free;
        AppShellField.SetValue(null, shell);
        try
        {
            await run(shell);
        }
        finally
        {
            shell.ZaPayrollHub.CloseAll();
            AppShellField.SetValue(null, null);
        }
    }

    private static bool AnySouthAfricanWindowOpen(ZaPayrollHubViewModel hub) =>
        hub.EmployeeModal.IsOpen || hub.SetupModal.IsOpen || hub.PayRunModal.IsOpen || hub.RemittanceModal.IsOpen || hub.Emp201Modal.IsOpen
        || hub.FilingsModal.IsOpen || hub.Emp501Modal.IsOpen || hub.UifDeclarationModal.IsOpen || hub.FinalPayModal.IsOpen;

    private static EmployeeDisplayItem Row(EmployeesPageViewModel page, string name) => page.Employees.Single(e => e.Name == name);

    [Fact]
    public void SouthAfricanPayrollIsReleased()
    {
        Assert.True(ZaPayrollRelease.Ready);
        Assert.Equal(PayrollRegion.SouthAfrica, PayrollRegions.For("South Africa"));
        Assert.True(PayrollAccess.CoversCountry("South Africa"));
    }

    [Fact]
    public Task AddEmployeeOpensOnlyTheSouthAfricanEmployeeWindow()
    {
        Bakery();

        return WithShell(payrollPlan: true, shell =>
        {
            var page = new EmployeesPageViewModel { HasPayroll = true };
            page.AddEmployeeCommand.Execute(null);

            Assert.Equal(PayrollRegion.SouthAfrica, page.Region);
            Assert.True(page.IsSouthAfrica);
            Assert.False(page.IsCanada);
            Assert.True(shell.ZaPayrollHub.EmployeeModal.IsOpen);
            Assert.True(shell.ZaPayrollHub.EmployeeModal.IsAdding);
            Assert.False(shell.PayrollModalsViewModel.IsEmployeeModalOpen);
            Assert.False(shell.UsEmployeeModalViewModel.IsOpen);
            Assert.False(shell.IndiaEmployeeModalViewModel.IsOpen);
            page.Cleanup();
            return Task.CompletedTask;
        });
    }

    [Fact]
    public Task EditingAnEmployeeOpensTheSouthAfricanWindowOnThem()
    {
        Bakery();

        return WithShell(payrollPlan: true, shell =>
        {
            var page = new EmployeesPageViewModel { HasPayroll = true };
            page.EditEmployeeCommand.Execute(Row(page, "Ayesha Patel"));

            Assert.True(shell.ZaPayrollHub.EmployeeModal.IsOpen);
            Assert.False(shell.ZaPayrollHub.EmployeeModal.IsAdding);
            Assert.Equal("Edit employee: Ayesha Patel", shell.ZaPayrollHub.EmployeeModal.Title);
            Assert.False(shell.PayrollModalsViewModel.IsEmployeeModalOpen);
            Assert.False(shell.IndiaEmployeeModalViewModel.IsOpen);
            page.Cleanup();
            return Task.CompletedTask;
        });
    }

    [Fact]
    public Task RunPayrollOpensTheSouthAfricanPayRunWindowAndNotTheCanadianOne()
    {
        Bakery();

        return WithShell(payrollPlan: true, async shell =>
        {
            var page = new PayRunsPageViewModel { HasPayroll = true };
            await page.RunPayrollCommand.ExecuteAsync(null);

            Assert.True(shell.ZaPayrollHub.PayRunModal.IsOpen);
            Assert.False(shell.PayRunModalsViewModel.IsRunModalOpen);
            Assert.False(shell.IndiaPayRunModalViewModel.IsOpen);

            // A caller that asks the Canadian run window directly is sent to the South African one too.
            shell.ZaPayrollHub.PayRunModal.CloseCommand.Execute(null);
            shell.PayRunModalsViewModel.OpenRunModal();

            Assert.True(shell.ZaPayrollHub.PayRunModal.IsOpen);
            Assert.False(shell.PayRunModalsViewModel.IsRunModalOpen);
            page.Cleanup();
        });
    }

    [Fact]
    public Task PayrollSetupFilingsAndRecordPaymentsOpenTheirSouthAfricanWindows()
    {
        Bakery();

        return WithShell(payrollPlan: true, async shell =>
        {
            var page = new PayRunsPageViewModel { HasPayroll = true };
            page.OpenPayrollSetupCommand.Execute(null);
            page.OpenYearEndCommand.Execute(null);
            await page.RecordRemittanceCommand.ExecuteAsync(null);

            Assert.True(shell.ZaPayrollHub.SetupModal.IsOpen);
            Assert.True(shell.ZaPayrollHub.FilingsModal.IsOpen);
            Assert.True(shell.ZaPayrollHub.RemittanceModal.IsOpen);
            Assert.False(shell.UsPayrollSetupModalViewModel.IsOpen);
            Assert.False(shell.IndiaPayrollSetupModalViewModel.IsOpen);
            Assert.False(shell.YearEndModalViewModel.IsOpen);
            Assert.False(shell.IndiaRemittanceModalViewModel.IsPayDuesOpen);
            page.Cleanup();
        });
    }

    [Fact]
    public Task FinalPayOpensTheFinalPayWindowOnThatEmployee()
    {
        Bakery();

        return WithShell(payrollPlan: true, shell =>
        {
            var page = new EmployeesPageViewModel { HasPayroll = true };
            page.LeavingCommand.Execute(Row(page, "Ayesha Patel"));

            Assert.True(shell.ZaPayrollHub.FinalPayModal.IsOpen);
            Assert.Equal("Final pay: Ayesha Patel", shell.ZaPayrollHub.FinalPayModal.Title);
            Assert.False(shell.IndiaFinalSettlementModalViewModel.IsOpen);
            page.Cleanup();
            return Task.CompletedTask;
        });
    }

    [Fact]
    public Task ThePagesUseTheSouthAfricanColumnAndCards()
    {
        Bakery();

        return WithShell(payrollPlan: true, _ =>
        {
            var employees = new EmployeesPageViewModel { HasPayroll = true };
            var runs = new PayRunsPageViewModel { HasPayroll = true };

            Assert.Equal("Paid", employees.ProvinceLabel);
            Assert.Equal("Monthly", Row(employees, "Naledi Mokoena").Province);
            Assert.Equal("Weekly", Row(employees, "Lerato Khumalo").Province);
            Assert.True(runs.IsSouthAfrica);
            Assert.False(runs.IsCanada);
            Assert.Equal("Owed to SARS and funds", runs.RemittanceYearLabel);
            Assert.Equal("Due next", runs.RemittanceDueLabel);
            Assert.Equal("EMP201s, UIF declarations, EMP501 reconciliations and the COIDA Return of Earnings", runs.YearEndTip);
            employees.Cleanup();
            runs.Cleanup();
            return Task.CompletedTask;
        });
    }

    [Fact]
    public Task WithoutThePayrollPlanOnlyNewPayrollAsksToUpgrade()
    {
        Bakery();

        return WithShell(payrollPlan: false, async shell =>
        {
            ZaPayrollHubViewModel hub = shell.ZaPayrollHub;
            var employees = new EmployeesPageViewModel { HasPayroll = false };
            var runs = new PayRunsPageViewModel { HasPayroll = false };
            int asked = 0;
            employees.UpgradeRequested += (_, _) => asked++;
            runs.UpgradeRequested += (_, _) => asked++;
            EmployeeDisplayItem ayesha = Row(employees, "Ayesha Patel");

            employees.AddEmployeeCommand.Execute(null);
            await runs.RunPayrollCommand.ExecuteAsync(null);

            Assert.Equal(2, asked);
            Assert.False(AnySouthAfricanWindowOpen(hub));

            employees.EditEmployeeCommand.Execute(ayesha);
            Assert.True(hub.EmployeeModal.IsOpen);
            employees.LeavingCommand.Execute(ayesha);
            Assert.True(hub.FinalPayModal.IsOpen);
            runs.OpenPayrollSetupCommand.Execute(null);
            Assert.True(hub.SetupModal.IsOpen);
            await runs.RecordRemittanceCommand.ExecuteAsync(null);
            Assert.True(hub.RemittanceModal.IsOpen);
            runs.OpenYearEndCommand.Execute(null);
            Assert.True(hub.FilingsModal.IsOpen);

            Assert.Equal(2, asked);
            employees.Cleanup();
            runs.Cleanup();
        });
    }

    [Fact]
    public Task WithTheSwitchOffTheSameCompanyGetsTheCanadianWindows()
    {
        Bakery();

        return WithShell(payrollPlan: true, async shell =>
        {
            var release = new PayrollReleaseScope(southAfrica: false, singapore: SgPayrollRelease.Ready);
            try
            {
                var employees = new EmployeesPageViewModel { HasPayroll = true };
                var runs = new PayRunsPageViewModel { HasPayroll = true };
                employees.AddEmployeeCommand.Execute(null);
                await runs.RunPayrollCommand.ExecuteAsync(null);

                Assert.True(employees.IsCanada);
                Assert.False(employees.IsSouthAfrica);
                Assert.True(shell.PayrollModalsViewModel.IsEmployeeModalOpen);
                Assert.True(shell.PayRunModalsViewModel.IsRunModalOpen);
                Assert.False(AnySouthAfricanWindowOpen(shell.ZaPayrollHub));
                employees.Cleanup();
                runs.Cleanup();
            }
            finally
            {
                release.Dispose();
            }
        });
    }
}
