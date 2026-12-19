using System.Reflection;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Services;
using ArgoBooks.Tests.Services.Payroll.Us;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using ArgoBooks.ViewModels;
using ArgoBooks.ViewModels.Dashboard;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>A rate service whose first read waits until the test lets it finish, as the check of a cached edition can.</summary>
internal sealed class SlowUsRates : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-us-slow-" + Guid.NewGuid().ToString("N"));
    private readonly ManualResetEventSlim _check = new();

    public SlowUsRates()
    {
        Directory.CreateDirectory(Path.Combine(_cache, "PayrollUs"));
        File.WriteAllBytes(Path.Combine(_cache, "PayrollUs", "2026-07.json.gz"), UsRateTestData.Bytes(UsTestPayroll.Edition("2026-07")));

        // An edition with no built-in copy is checked on its first read, which here waits until the test lets it finish.
        Rates = new UsPayrollRateService(new UsCachePlatformService(_cache), UsRateTestData.Embedded(), _ =>
        {
            _check.Wait(TimeSpan.FromSeconds(10));
            return [];
        });
    }

    public UsPayrollRateService Rates { get; }

    public void Finish() => _check.Set();

    public void Dispose()
    {
        _check.Set();
        Rates.LoadAsync().Wait(TimeSpan.FromSeconds(10));
        _check.Dispose();
        Directory.Delete(_cache, recursive: true);
    }
}

/// <summary>The Pay runs page, its Run payroll button and the dashboard's payroll card while the first read of the US rates runs.</summary>
public class UsRateLoadingScreensTests : ModalViewModelTestBase
{
    private static readonly FieldInfo AppShellField =
        typeof(App).GetField("_appShellViewModel", BindingFlags.NonPublic | BindingFlags.Static)!;

    private void UsCompany(bool setUp)
    {
        Company.Settings.Company.Country = "United States";
        Company.Employees.Add(new Employee { Id = "EMP-001", Name = "Dana Smith", Province = "PA" });
        if (setUp)
        {
            Company.Settings.Company.Ein = "12-3456789";
            Company.Settings.Company.UsPayroll = new UsPayrollSetup { States = [new UsStateAccount { State = "PA", UnemploymentRate = 0.03m }] };
        }
    }

    [Fact]
    public async Task ThePayRunsPageFillsInWhatIsDueOnceTheRatesLoadWithoutWaitingForThem()
    {
        UsCompany(setUp: true);
        using var slow = new SlowUsRates();
        var page = new PayRunsPageViewModel { Rates = slow.Rates, HasPremium = true };

        page.Load();

        Assert.Equal(string.Empty, page.RemittanceDue);
        Assert.Equal("Loading the US payroll tables...", page.RemittanceDueQuebec);

        slow.Finish();
        await page.RatesLoaded;

        Assert.Equal(CurrencyService.Format(0m), page.RemittanceDue);
        Assert.NotEqual("Loading the US payroll tables...", page.RemittanceDueQuebec);
    }

    [Fact]
    public async Task TheDashboardsPayrollCardSaysItIsLoadingUntilTheRatesLoad()
    {
        UsCompany(setUp: true);
        using var slow = new SlowUsRates();

        Assert.Equal((string.Empty, "Loading..."), StatCardWidgetViewModel.PayrollRemittanceCard(Company, DateTime.Today, slow.Rates));

        slow.Finish();
        await slow.Rates.LoadAsync();

        Assert.Equal(CurrencyService.Format(0m), StatCardWidgetViewModel.PayrollRemittanceCard(Company, DateTime.Today, slow.Rates).Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RunPayrollOpensTheRunWindowWhileTheRatesLoadAndChecksSetupAfter(bool setUp)
    {
        UsCompany(setUp);
        using var slow = new SlowUsRates();
        var shell = new AppShellViewModel();
        AppShellField.SetValue(null, shell);
        try
        {
            var page = new PayRunsPageViewModel { Rates = slow.Rates, HasPremium = true };

            page.RunPayrollCommand.Execute(null);

            Assert.True(shell.PayRunModalsViewModel.IsRunModalOpen);
            Assert.False(shell.UsPayrollSetupModalViewModel.IsOpen);

            slow.Finish();
            await page.RunPayrollCommand.ExecutionTask!;

            Assert.Equal(setUp, shell.PayRunModalsViewModel.IsRunModalOpen);
            Assert.Equal(!setUp, shell.UsPayrollSetupModalViewModel.IsOpen);
        }
        finally
        {
            AppShellField.SetValue(null, null);
        }
    }
}
