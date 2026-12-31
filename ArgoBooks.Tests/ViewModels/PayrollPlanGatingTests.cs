using System.Reflection;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services;
using ArgoBooks.Tests.Services.Payroll;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Without the payroll plan only new payroll asks to upgrade, while everything already recorded stays open.</summary>
public class PayrollPlanGatingTests : ModalViewModelTestBase
{
    private static readonly FieldInfo AppShellField =
        typeof(App).GetField("_appShellViewModel", BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly PropertyInfo ConfirmationDialogProperty =
        typeof(App).GetProperty(nameof(App.ConfirmationDialog))!;

    private static readonly DateTime PayDate = new(DateTime.Today.Year, 1, 16);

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


    private PayRun AddApprovedRun(string id, DateTime payDate)
    {
        var run = new PayRun
        {
            Id = id,
            PayDate = payDate,
            PeriodStart = payDate.AddDays(-13),
            PeriodEnd = payDate,
            Lines =
            {
                new PayRunLine
                {
                    EmployeeId = "EMP-001", EmployeeName = "Dana Smith", Province = "AB", PayPeriodsPerYear = 26,
                    BasePay = 2000m, GrossPay = 2000m, CppEmployee = 110.99m, CppEmployer = 110.99m,
                    EiEmployee = 32.60m, EiEmployer = 45.64m, FederalTax = 180m, ProvincialTax = 70m, NetPay = 1606.41m,
                },
            },
        };
        Company.PayRuns.Add(run);
        new PayrollService().ApproveAndRecord(Company, run);
        return run;
    }

    private Employee AddEmployee()
    {
        var employee = new Employee { Id = "EMP-001", Name = "Dana Smith", Province = "AB" };
        Company.Employees.Add(employee);
        return employee;
    }

    [Fact]
    public void WithoutPayroll_RunPayrollAsksToUpgrade()
    {
        WithShell(shell =>
        {
            var page = new PayRunsPageViewModel();
            int asked = 0;
            page.UpgradeRequested += (_, _) => asked++;

            page.RunPayrollCommand.Execute(null);

            Assert.Equal(1, asked);
            Assert.False(shell.PayRunModalsViewModel.IsRunModalOpen);
            page.Cleanup();
            return 0;
        });
    }

    [Fact]
    public async Task WithoutPayroll_RecordRemittanceRecordsWhatIsOwed()
    {
        Company.Settings.Company.Country = "Canada";
        AddApprovedRun("PR-0001", PayDate.AddYears(-1));
        int expensesBefore = Company.Expenses.Count;
        var page = new PayRunsPageViewModel();
        int asked = 0;
        page.UpgradeRequested += (_, _) => asked++;
        var priorDialog = ConfirmationDialogProperty.GetValue(null);
        ConfirmationDialogProperty.SetValue(null, null);
        try
        {
            await page.RecordRemittanceCommand.ExecuteAsync(null);

            Assert.Equal(0, asked);
            Assert.Equal(expensesBefore + 1, Company.Expenses.Count);
        }
        finally
        {
            ConfirmationDialogProperty.SetValue(null, priorDialog);
            page.Cleanup();
        }
    }

    [Theory]
    [InlineData("Canada")]
    [InlineData("United States")]
    [InlineData("India")]
    [InlineData("South Africa")]
    [InlineData("Singapore")]
    public void WithoutPayroll_YearEndOpensWithoutAsking(string country)
    {
        using var release = new PayrollReleaseScope(southAfrica: true, singapore: true, ireland: true);
        Company.Settings.Company.Country = country;

        WithShell(shell =>
        {
            var page = new PayRunsPageViewModel();
            int asked = 0;
            page.UpgradeRequested += (_, _) => asked++;

            page.OpenYearEndCommand.Execute(null);

            Assert.Equal(0, asked);
            Assert.False(shell.UpgradeModalViewModel.IsOpen);
            if (country == "Canada")
                Assert.True(shell.YearEndModalViewModel.IsOpen);
            page.Cleanup();
            return 0;
        });
    }

    [Fact]
    public void WithoutPayroll_TheIrishFilingsAskToUpgrade_AsEveryIrishButtonDoes()
    {
        using var release = new PayrollReleaseScope(ireland: true);
        Company.Settings.Company.Country = "Ireland";

        WithShell(shell =>
        {
            var page = new PayRunsPageViewModel();
            int asked = 0;
            page.UpgradeRequested += (_, _) => asked++;

            page.OpenYearEndCommand.Execute(null);

            Assert.Equal(1, asked);
            Assert.False(shell.IePayrollHub.Submissions.IsOpen);
            Assert.False(shell.YearEndModalViewModel.IsOpen);
            page.Cleanup();
            return 0;
        });
    }

    [Theory]
    [InlineData("Canada")]
    [InlineData("United States")]
    [InlineData("India")]
    [InlineData("South Africa")]
    [InlineData("Singapore")]
    [InlineData("Ireland")]
    public void WithoutPayroll_OnlyNewPayrollAsksToUpgrade(string country)
    {
        using var release = new PayrollReleaseScope(southAfrica: true, singapore: true, ireland: true);
        Company.Settings.Company.Country = country;
        AddEmployee();

        WithShell(shell =>
        {
            var employees = new EmployeesPageViewModel();
            var runs = new PayRunsPageViewModel();
            int asked = 0;
            employees.UpgradeRequested += (_, _) => asked++;
            runs.UpgradeRequested += (_, _) => asked++;
            var item = employees.Employees.Single();

            employees.AddEmployeeCommand.Execute(null);
            employees.FinalSettlementCommand.Execute(item);
            runs.RunPayrollCommand.Execute(null);

            Assert.Equal(3, asked);
            Assert.False(shell.PayrollModalsViewModel.IsEmployeeModalOpen);
            Assert.False(shell.PayRunModalsViewModel.IsRunModalOpen);
            employees.Cleanup();
            runs.Cleanup();
            return 0;
        });
    }

    [Fact]
    public void WithoutPayroll_UsSetupOpens()
    {
        Company.Settings.Company.Country = "United States";

        WithShell(shell =>
        {
            var page = new PayRunsPageViewModel();
            int asked = 0;
            page.UpgradeRequested += (_, _) => asked++;

            page.OpenPayrollSetupCommand.Execute(null);

            Assert.Equal(0, asked);
            Assert.True(shell.UsPayrollSetupModalViewModel.IsOpen);
            page.Cleanup();
            return 0;
        });
    }

    [Fact]
    public void WithoutPayroll_RealRunsStayListed()
    {
        AddApprovedRun("PR-0001", PayDate);
        AddApprovedRun("PR-0002", PayDate.AddDays(14));

        var page = new PayRunsPageViewModel();
        try
        {
            Assert.Equal(2, page.PayRuns.Count);
            Assert.False(page.ShowTeaser);
            Assert.True(page.ShowPayrollUpgradePrompt);
        }
        finally
        {
            page.Cleanup();
        }
    }

    [Fact]
    public async Task WithoutPayroll_VoidStillWorks()
    {
        PayRun run = AddApprovedRun("PR-0001", PayDate);
        var page = new PayRunsPageViewModel();
        var priorDialog = ConfirmationDialogProperty.GetValue(null);
        ConfirmationDialogProperty.SetValue(null, null);
        try
        {
            await page.VoidRunCommand.ExecuteAsync(page.PayRuns.Single(r => r.Id == run.Id));

            Assert.Equal(PayRunStatus.Void, run.Status);
            Assert.Single(Company.PayRuns, r => r.VoidsPayRunId == run.Id);
        }
        finally
        {
            ConfirmationDialogProperty.SetValue(null, priorDialog);
            page.Cleanup();
        }
    }

    [Fact]
    public void WithoutPayroll_AddEmployeeAsksToUpgrade()
    {
        WithShell(shell =>
        {
            var page = new EmployeesPageViewModel();
            int asked = 0;
            page.UpgradeRequested += (_, _) => asked++;

            page.AddEmployeeCommand.Execute(null);

            Assert.Equal(1, asked);
            Assert.False(shell.PayrollModalsViewModel.IsEmployeeModalOpen);
            page.Cleanup();
            return 0;
        });
    }

    [Fact]
    public void WithoutPayroll_EditRoeAndArchiveWork()
    {
        Company.Settings.Company.Country = "Canada";
        Employee employee = AddEmployee();

        WithShell(shell =>
        {
            var page = new EmployeesPageViewModel();
            int asked = 0;
            page.UpgradeRequested += (_, _) => asked++;
            var item = page.Employees.Single();

            page.EditEmployeeCommand.Execute(item);
            page.RecordOfEmploymentCommand.Execute(item);
            page.ArchiveEmployeeCommand.Execute(item);

            Assert.Equal(0, asked);
            Assert.True(shell.PayrollModalsViewModel.IsEmployeeModalOpen);
            Assert.True(employee.IsArchived);
            page.Cleanup();
            return 0;
        });
    }

    [Fact]
    public void WithoutPayroll_EmployeesStayListed()
    {
        AddEmployee();

        var page = new EmployeesPageViewModel();
        try
        {
            Assert.Single(page.Employees);
            Assert.True(page.ShowPayrollUpgradePrompt);
        }
        finally
        {
            page.Cleanup();
        }
    }

    [Fact]
    public void WithPayroll_AddEmployeeOpensTheForm()
    {
        Company.Settings.Company.Country = "Canada";

        WithShell(shell =>
        {
            var page = new EmployeesPageViewModel { HasPayroll = true };
            int asked = 0;
            page.UpgradeRequested += (_, _) => asked++;

            page.AddEmployeeCommand.Execute(null);

            Assert.Equal(0, asked);
            Assert.True(shell.PayrollModalsViewModel.IsEmployeeModalOpen);
            page.Cleanup();
            return 0;
        });
    }

    [Fact]
    public void PlanChange_UnlocksBothPages()
    {
        var employees = new EmployeesPageViewModel();
        var runs = new PayRunsPageViewModel();
        try
        {
            Assert.False(employees.HasPayroll);
            Assert.False(runs.HasPayroll);

            App.RaisePlanStatusChanged(true, true, true);

            Assert.True(employees.HasPayroll);
            Assert.True(runs.HasPayroll);
        }
        finally
        {
            employees.Cleanup();
            runs.Cleanup();
        }
    }

    [Theory]
    [InlineData("United States", "Your plan covers Canadian payroll. US payroll needs Premium with payroll.")]
    [InlineData("India", "Your plan covers Canadian payroll. Indian payroll needs Premium with payroll.")]
    [InlineData("South Africa", "Your plan covers Canadian payroll. South African payroll needs Premium with payroll.")]
    [InlineData("Singapore", "Your plan covers Canadian payroll. Singapore payroll needs Premium with payroll.")]
    [InlineData("Ireland", "Your plan covers Canadian payroll. Irish payroll needs Premium with payroll.")]
    public void CanadianPayrollElsewhere_BothPagesNameTheCountryThePlanDoesNotCover(string country, string message)
    {
        using var release = new PayrollReleaseScope(southAfrica: true, singapore: true, ireland: true);
        Company.Settings.Company.Country = country;
        var employees = new EmployeesPageViewModel();
        var runs = new PayRunsPageViewModel();
        try
        {
            App.RaisePlanStatusChanged(true, true, false, canadianPayrollOnly: true);

            Assert.Equal(message, employees.PayrollUpgradeTitle);
            Assert.Equal(message, runs.PayrollUpgradeTitle);

            App.RaisePlanStatusChanged(false, false, false);

            Assert.Equal("Running payroll needs Premium with payroll", runs.PayrollUpgradeTitle);
        }
        finally
        {
            employees.Cleanup();
            runs.Cleanup();
        }
    }
}
