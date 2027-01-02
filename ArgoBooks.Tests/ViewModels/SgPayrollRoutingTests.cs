using System.Reflection;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;
using ArgoBooks.Tests.Services.DueDates;
using ArgoBooks.Tests.Services.Payroll.Sg;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>With Singapore payroll released, a Singapore company's payroll pages and Due dates rows open the Singapore windows on the hub, and only new payroll needs the payroll plan.</summary>
public class SgPayrollRoutingTests : ModalViewModelTestBase
{
    private static readonly FieldInfo AppShellField =
        typeof(App).GetField("_appShellViewModel", BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly DateTime YearEndDay = new(2027, 1, 8);

    private static CompanyData Bakery()
    {
        CompanyData data = SgSampleStaff.Company();
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(data));
        return data;
    }

    // The windows read the shared editions, so reading them first lets each window open at once rather than after a background load.
    private static async Task WithShell(bool payrollPlan, Func<AppShellViewModel, Task> run)
    {
        await SgPayrollRateService.Shared.LoadAsync();
        var shell = new AppShellViewModel();
        shell.SidebarViewModel.Plan = payrollPlan ? PlanTier.PremiumPayroll : PlanTier.Free;
        AppShellField.SetValue(null, shell);
        try
        {
            await run(shell);
        }
        finally
        {
            shell.SgPayrollHub.CloseAll();
            AppShellField.SetValue(null, null);
        }
    }

    private static bool AnySingaporeWindowOpen(SgPayrollHubViewModel hub) =>
        hub.Setup.IsOpen || hub.PayItems.IsOpen || hub.Employee.IsOpen || hub.PayRun.IsOpen
        || hub.Remittance.IsOpen || hub.Filings.IsOpen || hub.Leaving.IsOpen;

    private static DueDatesModalViewModel DueDates(params DueDateItem[] items) =>
        new(new DueDatesService(new S23DueDates.Provider("payroll-sg", items)), () => YearEndDay);

    private static DueDateItem CpfRow() =>
        S23DueDates.Item("payroll-sg:cpf:2026-12", new DateTime(2027, 1, 14), DueDateKind.Payroll, new("CPF and SDL"), new("December pay"), 14_231.50m)
            with { Opens = SgPayrollDueDates.Opens };

    private static DueDateItem Ir8aRow() =>
        S23DueDates.Item("payroll-sg:ir8a:2026", new DateTime(2027, 3, 1), DueDateKind.Payroll, new("IR8A"), new("2026"), task: DueDateTask.File)
            with { Opens = SgPayrollDueDates.FilingsOpens };

    private static DueDateItem Ir21Row() =>
        S23DueDates.Item(SgPayrollDueDates.Ir21Prefix + SgSampleStaff.RizalId, new DateTime(2027, 1, 26), DueDateKind.Payroll, new("IR21"),
            new("Rizal bin Hamzah"), task: DueDateTask.File) with { Opens = SgPayrollDueDates.LeavingOpens };

    private static void Click(DueDatesModalViewModel window, string id)
    {
        window.Open();
        window.DueDates.Single(r => r.Row.Id == id).OpenCommand.Execute(null);
    }

    [Fact]
    public void SingaporePayrollIsReleased()
    {
        Assert.True(SgPayrollRelease.Ready);
        Assert.Equal(PayrollRegion.Singapore, PayrollRegions.For("Singapore"));
        Assert.True(PayrollAccess.CoversCountry("Singapore"));
    }

    [Fact]
    public Task TheEmployeesPageIsSingaporesAndAddEmployeeOpensOnlyTheSingaporeWindow()
    {
        Bakery();

        return WithShell(payrollPlan: true, shell =>
        {
            var page = new EmployeesPageViewModel { HasPayroll = true };
            page.AddEmployeeCommand.Execute(null);

            Assert.Equal(PayrollRegion.Singapore, page.Region);
            Assert.True(page.IsSingapore);
            Assert.False(page.IsCanada);
            Assert.True(shell.SgPayrollHub.Employee.IsOpen);
            Assert.True(shell.SgPayrollHub.Employee.IsAdding);
            Assert.False(shell.PayrollModalsViewModel.IsEmployeeModalOpen);
            Assert.False(shell.UsEmployeeModalViewModel.IsOpen);
            Assert.False(shell.IndiaEmployeeModalViewModel.IsOpen);
            page.Cleanup();
            return Task.CompletedTask;
        });
    }

    [Fact]
    public Task EditingAnEmployeeOpensTheSingaporeWindowOnThem()
    {
        Bakery();

        return WithShell(payrollPlan: true, shell =>
        {
            var page = new EmployeesPageViewModel { HasPayroll = true };
            page.EditEmployeeCommand.Execute(page.Employees.Single(e => e.Id == SgSampleStaff.ChenId));

            Assert.True(shell.SgPayrollHub.Employee.IsOpen);
            Assert.False(shell.SgPayrollHub.Employee.IsAdding);
            Assert.Equal("Edit employee: Chen Mei Ling", shell.SgPayrollHub.Employee.Title);
            Assert.False(shell.PayrollModalsViewModel.IsEmployeeModalOpen);
            Assert.False(shell.IndiaEmployeeModalViewModel.IsOpen);
            page.Cleanup();
            return Task.CompletedTask;
        });
    }

    [Fact]
    public Task RunPayrollOpensTheSingaporePayRunWindowAndNotTheCanadianOne()
    {
        Bakery();

        return WithShell(payrollPlan: true, async shell =>
        {
            var page = new PayRunsPageViewModel { HasPayroll = true };
            await page.RunPayrollCommand.ExecuteAsync(null);

            Assert.True(shell.SgPayrollHub.PayRun.IsOpen);
            Assert.False(shell.PayRunModalsViewModel.IsRunModalOpen);
            Assert.False(shell.IndiaPayRunModalViewModel.IsOpen);
            page.Cleanup();
        });
    }

    [Fact]
    public Task PayrollSetupOpensTheSingaporeSetupAndItsPayItemsButtonOpensPayItems()
    {
        Bakery();

        return WithShell(payrollPlan: true, shell =>
        {
            var page = new PayRunsPageViewModel { HasPayroll = true };
            page.OpenPayrollSetupCommand.Execute(null);

            Assert.True(shell.SgPayrollHub.Setup.IsOpen);
            Assert.False(shell.IndiaPayrollSetupModalViewModel.IsOpen);

            shell.SgPayrollHub.Setup.OpenPayItemsCommand.Execute(null);

            Assert.True(shell.SgPayrollHub.PayItems.IsOpen);
            page.Cleanup();
            return Task.CompletedTask;
        });
    }

    [Fact]
    public Task RecordPaymentsAndFilingsOpenTheirSingaporeWindows()
    {
        Bakery();

        return WithShell(payrollPlan: true, async shell =>
        {
            var page = new PayRunsPageViewModel { HasPayroll = true };
            await page.RecordRemittanceCommand.ExecuteAsync(null);
            page.OpenYearEndCommand.Execute(null);

            Assert.True(shell.SgPayrollHub.Remittance.IsOpen);
            Assert.True(shell.SgPayrollHub.Filings.IsOpen);
            Assert.False(shell.IndiaRemittanceModalViewModel.IsPayDuesOpen);
            Assert.False(shell.YearEndModalViewModel.IsOpen);
            page.Cleanup();
        });
    }

    [Fact]
    public Task TheLeavingActionOpensTheLeavingWindowOnThatEmployee()
    {
        Bakery();

        return WithShell(payrollPlan: true, shell =>
        {
            var page = new EmployeesPageViewModel { HasPayroll = true };
            page.LeavingCommand.Execute(page.Employees.Single(e => e.Id == SgSampleStaff.RizalId));

            Assert.True(shell.SgPayrollHub.Leaving.IsOpen);
            Assert.Equal("Leaving · Rizal bin Hamzah", shell.SgPayrollHub.Leaving.Title);
            page.Cleanup();
            return Task.CompletedTask;
        });
    }

    [Fact]
    public Task DueDatesRowsOpenRecordPaymentsFilingsAndLeaving()
    {
        Bakery();

        return WithShell(payrollPlan: true, shell =>
        {
            SgPayrollHubViewModel hub = shell.SgPayrollHub;
            hub.Filings.AsOf = YearEndDay;
            DueDatesModalViewModel window = DueDates(CpfRow(), Ir8aRow(), Ir21Row());

            Click(window, "payroll-sg:cpf:2026-12");
            Assert.True(hub.Remittance.IsOpen);

            Click(window, "payroll-sg:ir8a:2026");
            Assert.True(hub.Filings.IsOpen);
            Assert.Equal(1, hub.Filings.Tab);
            Assert.Equal(2026, hub.Filings.Year);

            Click(window, SgPayrollDueDates.Ir21Prefix + SgSampleStaff.RizalId);
            Assert.True(hub.Leaving.IsOpen);
            Assert.Equal("Leaving · Rizal bin Hamzah", hub.Leaving.Title);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public Task WithoutThePayrollPlanOnlyNewPayrollAsksToUpgrade()
    {
        Bakery();

        return WithShell(payrollPlan: false, async shell =>
        {
            SgPayrollHubViewModel hub = shell.SgPayrollHub;
            var employees = new EmployeesPageViewModel { HasPayroll = false };
            var runs = new PayRunsPageViewModel { HasPayroll = false };
            int asked = 0;
            employees.UpgradeRequested += (_, _) => asked++;
            runs.UpgradeRequested += (_, _) => asked++;
            EmployeeDisplayItem rizal = employees.Employees.Single(e => e.Id == SgSampleStaff.RizalId);

            employees.AddEmployeeCommand.Execute(null);
            await runs.RunPayrollCommand.ExecuteAsync(null);

            Assert.Equal(2, asked);
            Assert.False(AnySingaporeWindowOpen(hub));

            employees.EditEmployeeCommand.Execute(rizal);
            Assert.True(hub.Employee.IsOpen);
            employees.LeavingCommand.Execute(rizal);
            Assert.True(hub.Leaving.IsOpen);
            runs.OpenPayrollSetupCommand.Execute(null);
            Assert.True(hub.Setup.IsOpen);
            await runs.RecordRemittanceCommand.ExecuteAsync(null);
            Assert.True(hub.Remittance.IsOpen);
            runs.OpenYearEndCommand.Execute(null);
            Assert.True(hub.Filings.IsOpen);

            Assert.Equal(2, asked);
            employees.Cleanup();
            runs.Cleanup();
        });
    }

    [Fact]
    public Task WithoutThePayrollPlanDueDatesRowsStillOpenTheirWindows()
    {
        Bakery();

        return WithShell(payrollPlan: false, shell =>
        {
            SgPayrollHubViewModel hub = shell.SgPayrollHub;
            hub.Filings.AsOf = YearEndDay;
            DueDatesModalViewModel window = DueDates(CpfRow(), Ir8aRow(), Ir21Row());

            Click(window, "payroll-sg:cpf:2026-12");
            Assert.True(hub.Remittance.IsOpen);

            Click(window, "payroll-sg:ir8a:2026");
            Assert.True(hub.Filings.IsOpen);

            Click(window, SgPayrollDueDates.Ir21Prefix + SgSampleStaff.RizalId);
            Assert.True(hub.Leaving.IsOpen);

            Assert.False(shell.UpgradeModalViewModel.IsOpen);
            return Task.CompletedTask;
        });
    }
}
