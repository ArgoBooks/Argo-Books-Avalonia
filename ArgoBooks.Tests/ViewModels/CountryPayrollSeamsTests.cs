using System.Reflection;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Tests.Services.Payroll;
using ArgoBooks.Tests.Services.Payroll.Us;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>A South African, Singapore or Irish company reaches its own payroll screens once its switch is on, and Canada's while it is off.</summary>
public class CountryPayrollSeamsTests : ModalViewModelTestBase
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

    private static PayrollReleaseScope SwitchOn(string country) =>
        new(southAfrica: country == "South Africa", singapore: country == "Singapore", ireland: country == "Ireland");

    private static PayrollRegion RegionOf(string country) => country switch
    {
        "South Africa" => PayrollRegion.SouthAfrica,
        "Ireland" => PayrollRegion.Ireland,
        _ => PayrollRegion.Singapore,
    };

    private static string EditionOf(string country) => country switch
    {
        "South Africa" => "ZA-2027",
        "Ireland" => "IE-2027",
        _ => "SG-2027",
    };

    private static void RaiseChanged(AppShellViewModel shell, string country)
    {
        if (country == "South Africa")
        {
            shell.ZaPayrollHub.RaiseChanged();
        }
        else if (country == "Ireland")
        {
            shell.IePayrollHub.RaiseChanged();
        }
        else
        {
            shell.SgPayrollHub.RaiseChanged();
        }
    }

    private PayRun AddRun(string id, string country, int day) =>
        AddRun(new PayRun
        {
            Id = id,
            RateEditionId = EditionOf(country),
            PayDate = new DateTime(2026, 11, day),
            PeriodStart = new DateTime(2026, 11, 1),
            PeriodEnd = new DateTime(2026, 11, 30),
            Status = PayRunStatus.Approved,
            Lines = [new PayRunLine { EmployeeId = "EMP-001", EmployeeName = "Thandi Nkosi", GrossPay = 20_000m, NetPay = 16_000m }],
        });

    private PayRun AddRun(PayRun run)
    {
        Company.PayRuns.Add(run);
        return run;
    }

    [Theory]
    [InlineData("South Africa")]
    [InlineData("Singapore")]
    [InlineData("Ireland")]
    public void TheEmployeesPageIsTheCountrysAndAddEmployeeOpensNoOtherCountrysWindow(string country)
    {
        using var release = SwitchOn(country);
        Company.Settings.Company.Country = country;

        WithShell(shell =>
        {
            var page = new EmployeesPageViewModel { HasPayroll = true };
            page.AddEmployeeCommand.Execute(null);

            Assert.Equal(RegionOf(country), page.Region);
            Assert.False(page.IsCanada);
            Assert.False(page.IsUnitedStates);
            Assert.False(page.IsIndia);
            Assert.Equal(country == "South Africa", page.IsSouthAfrica);
            Assert.Equal(country == "Singapore", page.IsSingapore);
            Assert.Equal(country == "Ireland", page.IsIreland);
            Assert.False(shell.PayrollModalsViewModel.IsEmployeeModalOpen);
            Assert.False(shell.UsEmployeeModalViewModel.IsOpen);
            Assert.False(shell.IndiaEmployeeModalViewModel.IsOpen);
            page.Cleanup();
        });
    }

    [Theory]
    [InlineData("South Africa")]
    [InlineData("Singapore")]
    [InlineData("Ireland")]
    public void EditingAnEmployeeOpensNoOtherCountrysWindow(string country)
    {
        using var release = SwitchOn(country);
        Company.Settings.Company.Country = country;
        Company.Employees.Add(new Employee { Id = "EMP-001", Name = "Thandi Nkosi" });

        WithShell(shell =>
        {
            var page = new EmployeesPageViewModel { HasPayroll = true };
            page.EditEmployeeCommand.Execute(Assert.Single(page.Employees));

            Assert.False(shell.PayrollModalsViewModel.IsEmployeeModalOpen);
            Assert.False(shell.UsEmployeeModalViewModel.IsOpen);
            Assert.False(shell.IndiaEmployeeModalViewModel.IsOpen);
            page.Cleanup();
        });
    }

    [Theory]
    [InlineData("South Africa")]
    [InlineData("Singapore")]
    [InlineData("Ireland")]
    public void RunPayrollLeavesTheCanadianPayRunWindowClosed(string country)
    {
        using var release = SwitchOn(country);
        Company.Settings.Company.Country = country;

        WithShell(shell =>
        {
            var page = new PayRunsPageViewModel { HasPayroll = true };
            page.RunPayrollCommand.Execute(null);
            Assert.False(shell.PayRunModalsViewModel.IsRunModalOpen);
            Assert.Equal(RegionOf(country), page.Region);
            Assert.False(page.IsCanada);

            shell.PayRunModalsViewModel.OpenRunModal();
            Assert.False(shell.PayRunModalsViewModel.IsRunModalOpen);
            page.Cleanup();
        });
    }

    [Theory]
    [InlineData("South Africa")]
    [InlineData("Singapore")]
    [InlineData("Ireland")]
    public void TheHubsChangedEventReloadsBothPayrollPagesUntilTheyAreCleanedUp(string country)
    {
        using var release = SwitchOn(country);
        Company.Settings.Company.Country = country;
        AddRun("PR-0001", country, 25);

        WithShell(shell =>
        {
            var runs = new PayRunsPageViewModel { HasPayroll = true };
            var employees = new EmployeesPageViewModel { HasPayroll = true };
            Assert.Single(runs.PayRuns);
            Assert.Empty(employees.Employees);

            AddRun("PR-0002", country, 26);
            Company.Employees.Add(new Employee { Id = "EMP-001", Name = "Thandi Nkosi" });
            RaiseChanged(shell, country);

            Assert.Equal(new[] { "PR-0002", "PR-0001" }, runs.PayRuns.Select(r => r.Id));
            Assert.Single(employees.Employees);

            runs.Cleanup();
            employees.Cleanup();
            AddRun("PR-0003", country, 27);
            RaiseChanged(shell, country);
            Assert.Equal(2, runs.PayRuns.Count);
        });
    }

    [Theory]
    [InlineData("South Africa")]
    [InlineData("Singapore")]
    public void WithoutThePayrollPlanTheLeavingActionOpensWithoutAsking(string country)
    {
        using var release = SwitchOn(country);
        Company.Settings.Company.Country = country;
        Company.Employees.Add(new Employee { Id = "EMP-001", Name = "Thandi Nkosi" });

        WithShell(shell =>
        {
            var page = new EmployeesPageViewModel { HasPayroll = false };
            int asked = 0;
            page.UpgradeRequested += (_, _) => asked++;

            page.LeavingCommand.Execute(Assert.Single(page.Employees));

            Assert.Equal(0, asked);
            Assert.True(country == "South Africa" ? shell.ZaPayrollHub.FinalPayModal.IsOpen : shell.SgPayrollHub.Leaving.IsOpen);
            page.Cleanup();
        });
    }

    [Fact]
    public void WithoutThePayrollPlanAnIrishLeavingAsksForTheUpgradeFirst()
    {
        using var release = SwitchOn("Ireland");
        Company.Settings.Company.Country = "Ireland";
        Company.Employees.Add(new Employee { Id = "EMP-001", Name = "Tomás Byrne" });

        WithShell(shell =>
        {
            var page = new EmployeesPageViewModel { HasPayroll = false };
            int asked = 0;
            page.UpgradeRequested += (_, _) => asked++;

            page.LeavingCommand.Execute(Assert.Single(page.Employees));

            Assert.Equal(1, asked);
            Assert.False(shell.IePayrollHub.Leaving.IsOpen);
            page.Cleanup();
        });
    }

    [Theory]
    [InlineData("South Africa")]
    [InlineData("Singapore")]
    [InlineData("Ireland")]
    public void ACountrysRunsKeepTheirRowsOnThePayRunsPage(string country)
    {
        using var release = SwitchOn(country);
        Company.Settings.Company.Country = country;
        PayRun run = AddRun("PR-0001", country, 25);

        PayRunDisplayItem item = PayRunDisplayItem.From(run, Company);

        Assert.Equal("PR-0001", item.Id);
        Assert.Equal("1", item.Employees);
        Assert.True(item.IsApproved);
    }

    [Theory]
    [InlineData("South Africa")]
    [InlineData("Singapore")]
    [InlineData("Ireland")]
    public void WhileTheSwitchIsOffTheCompanyGetsCanadianScreens(string country)
    {
        using var release = new PayrollReleaseScope(southAfrica: false, singapore: false, ireland: false);
        Company.Settings.Company.Country = country;

        WithShell(shell =>
        {
            var page = new EmployeesPageViewModel { HasPayroll = true };
            page.AddEmployeeCommand.Execute(null);

            Assert.True(page.IsCanada);
            Assert.False(page.IsSouthAfrica);
            Assert.False(page.IsSingapore);
            Assert.False(page.IsIreland);
            Assert.Equal("Province", page.ProvinceLabel);
            Assert.True(shell.PayrollModalsViewModel.IsEmployeeModalOpen);

            var runs = new PayRunsPageViewModel();
            Assert.True(runs.IsCanada);
            Assert.False(runs.IsIreland);
            Assert.Equal("Unlock Canadian Payroll", runs.UnlockTitle);
            page.Cleanup();
            runs.Cleanup();
        });
    }

    [Theory]
    [InlineData(PayrollRegion.SouthAfrica, "ZA")]
    [InlineData(PayrollRegion.Singapore, "SG")]
    [InlineData(PayrollRegion.Ireland, "IE")]
    [InlineData(PayrollRegion.India, "IN")]
    [InlineData(PayrollRegion.UnitedStates, "US")]
    [InlineData(PayrollRegion.Canada, "CA")]
    public void PayRunEventsNameTheCountry(PayrollRegion region, string code) =>
        Assert.Equal(code, PayRunModalsViewModel.TelemetryRegionFor(region));

    [Fact]
    public void FourWeeklyPayIsOfferedOnlyInTheIrishEmployeeWindow()
    {
        using var release = new PayrollReleaseScope(southAfrica: true, singapore: true, ireland: true);

        Assert.DoesNotContain(PayFrequency.FourWeekly, new PayrollModalsViewModel().Frequencies);
        Assert.DoesNotContain(PayFrequency.FourWeekly, new UsEmployeeModalViewModel(UsTestPayroll.Areas()).Frequencies);
        Assert.DoesNotContain(new ZaEmployeeModalViewModel().Frequencies, choice => choice.Value == PayFrequency.FourWeekly);
        Assert.Contains(PayFrequency.FourWeekly, IeFrequencies.All);
        Assert.Contains("Four-weekly", new IeEmployeeModalViewModel().Frequencies);
    }
}
