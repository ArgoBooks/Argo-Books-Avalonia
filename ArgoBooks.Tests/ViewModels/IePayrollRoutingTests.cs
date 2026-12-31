using System.Reflection;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Services;
using ArgoBooks.Tests.Services.DueDates;
using ArgoBooks.Tests.Services.Payroll;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>With Irish payroll released, an Irish company's payroll pages and Due dates rows open the Irish windows on the hub, and every one of them needs the payroll plan.</summary>
public class IePayrollRoutingTests : ModalViewModelTestBase
{
    private static readonly FieldInfo AppShellField =
        typeof(App).GetField("_appShellViewModel", BindingFlags.NonPublic | BindingFlags.Static)!;

    public IePayrollRoutingTests() => IeSampleCompany.Fill(Company);

    private static async Task WithShell(bool payrollPlan, Func<AppShellViewModel, Task> run, bool ireland = true)
    {
        using var release = new PayrollReleaseScope(ireland: ireland);
        var shell = new AppShellViewModel();
        shell.SidebarViewModel.Plan = payrollPlan ? PlanTier.PremiumPayroll : PlanTier.Free;
        AppShellField.SetValue(null, shell);
        try
        {
            await run(shell);
        }
        finally
        {
            shell.IePayrollHub.CloseAll();
            AppShellField.SetValue(null, null);
        }
    }

    private static bool AnyIrishWindowOpen(IePayrollHubViewModel hub) =>
        hub.Setup.IsOpen || hub.Employee.IsOpen || hub.Leaving.IsOpen || hub.Rpn.IsOpen
        || hub.Submissions.IsOpen || hub.AutoEnrolment.IsOpen || hub.PayRun.IsOpen;

    private static DueDateItem Row(string id, string opens) =>
        S23DueDates.Item(id, new DateTime(2027, 2, 14), DueDateKind.Payroll, new("Row"), new("January")) with { Opens = opens };

    private static DueDatesModalViewModel DueDates() =>
        new(new DueDatesService(new S23DueDates.Provider("payroll-ie",
            Row("payroll-ie:submission:PR-IE-5", IePayrollHubViewModel.SubmissionsOpens),
            Row("payroll-ie:statement:2027-01", IePayrollHubViewModel.StatementOpens),
            Row("payroll-ie:myfuturefund:2027-01-29", IePayrollHubViewModel.MyFutureFundOpens),
            Row("payroll-ie:leaving:EMP-TOMAS", IePayrollHubViewModel.LeavingOpens),
            Row("payroll-ie:rpn:2028", IePayrollHubViewModel.RpnOpens))), () => IeSampleCompany.AsOf);

    private static void Click(DueDatesModalViewModel window, string id)
    {
        window.Open();
        window.DueDates.Single(r => r.Row.Id == id).OpenCommand.Execute(null);
    }

    [Fact]
    public Task TheEmployeesPageIsIrelandsAndItsActionsOpenTheIrishWindows()
    {
        return WithShell(payrollPlan: true, shell =>
        {
            IePayrollHubViewModel hub = shell.IePayrollHub;
            var page = new EmployeesPageViewModel { HasPayroll = true };

            Assert.Equal(PayrollRegion.Ireland, page.Region);
            Assert.True(page.IsIreland);
            Assert.False(page.IsCanada);

            page.AddEmployeeCommand.Execute(null);
            Assert.True(hub.Employee.IsOpen);
            Assert.True(hub.Employee.IsAdding);
            Assert.False(shell.PayrollModalsViewModel.IsEmployeeModalOpen);

            page.EditEmployeeCommand.Execute(page.Employees.Single(e => e.Id == "EMP-SIOBHAN"));
            Assert.False(hub.Employee.IsAdding);
            Assert.Equal("Edit employee: Siobhán Walsh", hub.Employee.Title);

            page.LeavingCommand.Execute(page.Employees.Single(e => e.Id == "EMP-TOMAS"));
            Assert.True(hub.Leaving.IsOpen);
            Assert.Equal("Leaving · Tomás Byrne", hub.Leaving.Title);
            page.Cleanup();
            return Task.CompletedTask;
        });
    }

    [Fact]
    public Task ThePayRunsPageButtonsOpenTheIrishWindows()
    {
        return WithShell(payrollPlan: true, async shell =>
        {
            IePayrollHubViewModel hub = shell.IePayrollHub;
            var page = new PayRunsPageViewModel { HasPayroll = true };
            Assert.True(page.IsIreland);

            await page.RunPayrollCommand.ExecuteAsync(null);
            Assert.True(hub.PayRun.IsOpen);
            Assert.False(shell.PayRunModalsViewModel.IsRunModalOpen);

            page.OpenPayrollSetupCommand.Execute(null);
            Assert.True(hub.Setup.IsOpen);
            Assert.False(shell.UsPayrollSetupModalViewModel.IsOpen);

            page.OpenRpnsCommand.Execute(null);
            Assert.True(hub.Rpn.IsOpen);

            page.OpenMyFutureFundCommand.Execute(null);
            Assert.True(hub.AutoEnrolment.IsOpen);

            page.OpenSubmissionsCommand.Execute(null);
            Assert.True(hub.Submissions.IsOpen);
            Assert.Equal(IeSubmissionsModalViewModel.SubmissionsTab, hub.Submissions.Tab);

            await page.RecordRemittanceCommand.ExecuteAsync(null);
            Assert.Equal(IeSubmissionsModalViewModel.StatementTab, hub.Submissions.Tab);
            Assert.False(shell.UsRemittanceModalViewModel.IsOpen);

            page.OpenYearEndCommand.Execute(null);
            Assert.Equal(IeSubmissionsModalViewModel.SubmissionsTab, hub.Submissions.Tab);
            Assert.False(shell.YearEndModalViewModel.IsOpen);

            page.CorrectRunCommand.Execute(page.PayRuns.Single(r => r.Id == "PR-IE-4"));
            Assert.Equal("PR-IE-4", hub.Submissions.Correcting?.Id);
            page.Cleanup();
        });
    }

    [Fact]
    public Task TheSharedRunPayrollWindowSendsAnIrishCompanyToItsOwn()
    {
        return WithShell(payrollPlan: true, shell =>
        {
            shell.PayRunModalsViewModel.OpenRunModal();

            Assert.True(shell.IePayrollHub.PayRun.IsOpen);
            Assert.False(shell.PayRunModalsViewModel.IsRunModalOpen);
            Assert.Equal("IE", PayRunModalsViewModel.TelemetryRegionFor(PayrollRegion.Ireland));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public Task DueDatesRowsOpenTheirIrishWindows()
    {
        return WithShell(payrollPlan: true, shell =>
        {
            IePayrollHubViewModel hub = shell.IePayrollHub;
            DueDatesModalViewModel window = DueDates();

            Click(window, "payroll-ie:submission:PR-IE-5");
            Assert.True(hub.Submissions.IsOpen);
            Assert.Equal(IeSubmissionsModalViewModel.SubmissionsTab, hub.Submissions.Tab);
            Assert.Equal("payroll-ie:submission:PR-IE-5", hub.Submissions.OpenedFrom?.Id);

            Click(window, "payroll-ie:statement:2027-01");
            Assert.Equal(IeSubmissionsModalViewModel.StatementTab, hub.Submissions.Tab);

            Click(window, "payroll-ie:myfuturefund:2027-01-29");
            Assert.True(hub.AutoEnrolment.IsOpen);
            Assert.Equal("payroll-ie:myfuturefund:2027-01-29", hub.AutoEnrolment.OpenedFrom?.Id);

            Click(window, "payroll-ie:leaving:EMP-TOMAS");
            Assert.True(hub.Leaving.IsOpen);
            Assert.Equal("Leaving · Tomás Byrne", hub.Leaving.Title);

            Click(window, "payroll-ie:rpn:2028");
            Assert.True(hub.Rpn.IsOpen);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public Task WithoutThePayrollPlanEveryPageActionAsksToUpgrade()
    {
        return WithShell(payrollPlan: false, async shell =>
        {
            IePayrollHubViewModel hub = shell.IePayrollHub;
            var employees = new EmployeesPageViewModel { HasPayroll = false };
            var runs = new PayRunsPageViewModel { HasPayroll = false };
            int asked = 0;
            employees.UpgradeRequested += (_, _) => asked++;
            runs.UpgradeRequested += (_, _) => asked++;
            EmployeeDisplayItem tomas = employees.Employees.Single(e => e.Id == "EMP-TOMAS");
            PayRunDisplayItem week4 = runs.PayRuns.Single(r => r.Id == "PR-IE-4");

            employees.AddEmployeeCommand.Execute(null);
            employees.EditEmployeeCommand.Execute(tomas);
            employees.LeavingCommand.Execute(tomas);
            await runs.RunPayrollCommand.ExecuteAsync(null);
            runs.OpenPayrollSetupCommand.Execute(null);
            runs.OpenRpnsCommand.Execute(null);
            runs.OpenSubmissionsCommand.Execute(null);
            runs.OpenMyFutureFundCommand.Execute(null);
            await runs.RecordRemittanceCommand.ExecuteAsync(null);
            runs.OpenYearEndCommand.Execute(null);
            runs.CorrectRunCommand.Execute(week4);
            await runs.VoidRunCommand.ExecuteAsync(week4);

            Assert.Equal(12, asked);
            Assert.False(AnyIrishWindowOpen(hub));
            Assert.Equal(PayRunStatus.Approved, Company.PayRuns.Single(r => r.Id == "PR-IE-4").Status);
            employees.Cleanup();
            runs.Cleanup();
        });
    }

    [Fact]
    public Task WithoutThePayrollPlanDueDatesRowsOpenTheUpgradeWithTheIrishPitch()
    {
        return WithShell(payrollPlan: false, shell =>
        {
            IePayrollHubViewModel hub = shell.IePayrollHub;
            DueDatesModalViewModel window = DueDates();

            Click(window, "payroll-ie:submission:PR-IE-5");
            Click(window, "payroll-ie:leaving:EMP-TOMAS");

            Assert.False(AnyIrishWindowOpen(hub));
            Assert.True(shell.UpgradeModalViewModel.IsOpen);
            Assert.Equal(
                "Run Irish payroll: RPNs, PAYE, USC, PRSI and MyFutureFund, with the files ROS and the MyFutureFund portal take.",
                UpgradeModalViewModel.PayrollPitchFor(Company.Settings.Company.Country));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public Task TheCanadianPlanAsksAnIrishCompanyToAddIrishPayroll()
    {
        return WithShell(payrollPlan: false, shell =>
        {
            shell.SidebarViewModel.Plan = PlanTier.PremiumPayrollCanada;

            Assert.False(App.HasPayrollFeatures);
            Assert.True(App.PayrollCoversCanadaOnly);

            IePayrollWindows.OpenSetup();

            Assert.False(shell.IePayrollHub.Setup.IsOpen);
            Assert.True(shell.UpgradeModalViewModel.IsOpen);
            Assert.Equal("Your plan covers Canadian payroll. Irish payroll needs Premium with payroll.", shell.UpgradeModalViewModel.Notice);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public Task WithTheSwitchOffAnIrishCompanyStillGetsCanadasPayroll()
    {
        return WithShell(payrollPlan: true, ireland: false, run: shell =>
        {
            var employees = new EmployeesPageViewModel { HasPayroll = true };
            var runs = new PayRunsPageViewModel { HasPayroll = true };

            Assert.Equal(PayrollRegion.Canada, employees.Region);
            Assert.False(runs.IsIreland);

            employees.AddEmployeeCommand.Execute(null);
            Assert.True(shell.PayrollModalsViewModel.IsEmployeeModalOpen);
            Assert.False(AnyIrishWindowOpen(shell.IePayrollHub));
            employees.Cleanup();
            runs.Cleanup();
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void TheDashboardCardCountsWhatIrishPayrollStillOwes()
    {
        using var release = new PayrollReleaseScope(ireland: true);

        (string value, string secondary) = ArgoBooks.ViewModels.Dashboard.StatCardWidgetViewModel.PayrollRemittanceCard(Company, IeSampleCompany.AsOf);

        decimal owing = PayrollBooks.OwingAsOf(Company, IeSampleCompany.AsOf).Sum(o => o.Amount);
        Assert.True(owing > 5_020.13m);
        Assert.Equal(CurrencyService.Format(owing), value);
        Assert.Equal("Owed to government", secondary);
    }
}
