using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Services;
using ArgoBooks.Tests.Services.Payroll.Us;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class PayRunsPageViewModelTests : ModalViewModelTestBase
{
    /// <summary>The Net column matches the review step, the pay stub and the bank transfer, which all include mileage.</summary>
    [Fact]
    public void NetColumn_ShowsWhatWasPaid_IncludingMileage()
    {
        var run = new PayRun
        {
            Id = "PR-0001",
            PayDate = new DateTime(2026, 8, 14),
            PeriodStart = new DateTime(2026, 8, 1),
            PeriodEnd = new DateTime(2026, 8, 14),
            Status = PayRunStatus.Approved,
            Lines = [new PayRunLine { NetPay = 1500m, Mileage = 109.50m }, new PayRunLine { NetPay = 1200m }],
        };

        var item = PayRunDisplayItem.From(run, Company);

        Assert.Equal(CurrencyService.Format(2809.50m), item.Net);
    }

    [Fact]
    public async Task VoidingAUsRunKeepsTheNegatedUsPart()
    {
        Company.Settings.Company.Country = "United States";
        Company.Employees.Add(new Employee
        {
            Id = "EMP-001", Name = "Pat Lee", Province = "CA", PayType = PayType.Salary, PayRate = 52_000m,
            PayFrequency = PayFrequency.Biweekly, Us = new UsEmployee(),
        });
        var service = UsTestPayroll.Service();
        var run = service.CreateDraft(Company, new DateTime(2026, 8, 14), new DateTime(2026, 8, 1), new DateTime(2026, 8, 14))!;
        Company.PayRuns.Add(run);
        service.ApproveAndRecord(Company, run);
        var remittance = run.TotalRemittance;
        var page = new PayRunsPageViewModel();

        await page.VoidRunCommand.ExecuteAsync(PayRunDisplayItem.From(run, Company));

        var reversal = Company.PayRuns.Single(r => r.VoidsPayRunId == run.Id);
        Assert.Equal(run.Lines[0].Us!.Taxes.Select(t => -t.Employee), reversal.Lines[0].Us!.Taxes.Select(t => t.Employee));
        Assert.True(remittance > 0m);
        Assert.Equal(-remittance, reversal.TotalRemittance);
    }

    [Theory]
    [InlineData(5, true)]
    [InlineData(0, false)]
    public async Task VoidWarnsWhenALaterRunCollectedTheShortfall(int collected, bool warns)
    {
        Company.Settings.Company.Country = "United States";
        static PayRun Run(string id, int day, UsTaxLine tax) => new()
        {
            Id = id,
            PayDate = new DateTime(2026, 7, day),
            PeriodStart = new DateTime(2026, 7, 1),
            PeriodEnd = new DateTime(2026, 7, day),
            Status = PayRunStatus.Approved,
            Lines = [new PayRunLine { EmployeeId = "EMP-001", EmployeeName = "Pat Lee", Us = new UsPayLine { Taxes = [tax] } }],
        };
        var run = Run("PR-0001", 3, new UsTaxLine { Code = "socialSecurity", TipShortfall = 43.53m });
        Company.PayRuns.Add(run);
        Company.PayRuns.Add(Run("PR-0002", 17, new UsTaxLine { Code = "socialSecurity", CollectedForEarlier = collected }));
        var dialog = new ConfirmationDialogViewModel();
        var property = typeof(App).GetProperty(nameof(App.ConfirmationDialog))!;
        var prior = property.GetValue(null);
        property.SetValue(null, dialog);
        var page = new PayRunsPageViewModel();
        try
        {
            var voiding = page.VoidRunCommand.ExecuteAsync(PayRunDisplayItem.From(run, Company));

            Assert.Equal(warns, dialog.Message.Contains(
                "A later pay run already took back tax on tips that this run could not collect from Pat Lee. "
                + "Voiding this run leaves that later amount as it is."));
            dialog.CancelActionCommand.Execute(null);
            await voiding;
        }
        finally
        {
            property.SetValue(null, prior);
            page.Cleanup();
        }
    }

    [Fact]
    public void CanadianRunTotalsIgnoreTheUsPart()
    {
        var line = new PayRunLine
        {
            GrossPay = 2000m, CppEmployee = 100m, CppEmployer = 100m, EiEmployee = 30m, EiEmployer = 42m,
            FederalTax = 200m, ProvincialTax = 80m,
        };
        var run = new PayRun { Lines = [line] };

        Assert.Equal(552m, run.TotalRemittance);
        Assert.Equal(2142m, run.TotalCost);
    }

    [Theory]
    [InlineData(true, "US")]
    [InlineData(false, "CA")]
    public void PayRunEvents_NameTheCountryOfThePayroll(bool isUnitedStates, string expected)
    {
        Assert.Equal(expected, PayRunModalsViewModel.TelemetryRegionFor(isUnitedStates));
    }
}
