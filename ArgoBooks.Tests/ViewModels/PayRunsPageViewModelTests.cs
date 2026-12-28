using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Services;
using ArgoBooks.Tests.Services.Payroll.Us;
using ArgoBooks.ViewModels;
using ArgoBooks.Core.Services.Payroll;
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

    private static PayRun TipRun(string id, int day, UsTaxLine tax, string employeeId = "EMP-001", PayRunStatus status = PayRunStatus.Approved,
        string? voids = null) => new()
    {
        Id = id,
        PayDate = new DateTime(2026, 7, day),
        PeriodStart = new DateTime(2026, 7, 1),
        PeriodEnd = new DateTime(2026, 7, day),
        Status = status,
        VoidsPayRunId = voids,
        Lines = [new PayRunLine { EmployeeId = employeeId, EmployeeName = employeeId == "EMP-001" ? "Pat Lee" : "Sam Roe", Us = new UsPayLine { Taxes = [tax] } }],
    };

    private async Task<string> VoidMessage(PayRun run)
    {
        Company.Settings.Company.Country = "United States";
        var dialog = new ConfirmationDialogViewModel();
        var property = typeof(App).GetProperty(nameof(App.ConfirmationDialog))!;
        var prior = property.GetValue(null);
        property.SetValue(null, dialog);
        var page = new PayRunsPageViewModel();
        try
        {
            var voiding = page.VoidRunCommand.ExecuteAsync(PayRunDisplayItem.From(run, Company));
            var message = dialog.Message;
            dialog.CancelActionCommand.Execute(null);
            await voiding;
            return message;
        }
        finally
        {
            property.SetValue(null, prior);
            page.Cleanup();
        }
    }

    private static string Refund(string name, decimal amount) =>
        $"A later pay run took back {CurrencyService.Format(amount)} of tax on tips from {name} that this run could not collect. "
        + "After voiding, that much was withheld too much; refund it to them.";

    private static UsTaxLine Short(string code, decimal amount) => new() { Code = code, TipShortfall = amount };

    private static UsTaxLine Collected(string code, decimal amount) => new() { Code = code, CollectedForEarlier = amount };

    [Theory]
    [InlineData(500, 500)]
    [InlineData(5_000, 4_353)]
    [InlineData(0, 0)]
    public async Task VoidNamesWhatALaterRunCollectedForThisRun(int collectedCents, int refundCents)
    {
        decimal collected = collectedCents / 100m, refund = refundCents / 100m;
        var run = TipRun("PR-0001", 3, Short("social-security", 43.53m));
        Company.PayRuns.Add(run);
        Company.PayRuns.Add(TipRun("PR-0002", 17, Collected("social-security", collected)));

        var message = await VoidMessage(run);

        Assert.Equal(refund > 0m, message.Contains(Refund("Pat Lee", refund)));
        Assert.Equal(refund > 0m, message.Contains("refund it to them"));
    }

    [Fact]
    public async Task VoidAddsSocialSecurityAndMedicareCollectedLater()
    {
        var run = TipRun("PR-0001", 3, Short("social-security", 43.53m));
        run.Lines[0].Us!.Taxes.Add(Short("medicare", 14.50m));
        Company.PayRuns.Add(run);
        var later = TipRun("PR-0002", 17, Collected("social-security", 43.53m));
        later.Lines[0].Us!.Taxes.Add(Collected("medicare", 14.50m));
        Company.PayRuns.Add(later);

        Assert.Contains(Refund("Pat Lee", 58.03m), await VoidMessage(run));
    }

    [Fact]
    public async Task VoidCountsOnlyWhatAnOlderShortfallLeftOfALaterCollection()
    {
        // 17 July's 20.00 first takes the 10.00 still open from 1 July, so 10.00 of it was for 3 July.
        Company.PayRuns.Add(TipRun("PR-0001", 1, Short("social-security", 10m)));
        var run = TipRun("PR-0002", 3, Short("social-security", 43.53m));
        Company.PayRuns.Add(run);
        Company.PayRuns.Add(TipRun("PR-0003", 17, Collected("social-security", 20m)));

        Assert.Contains(Refund("Pat Lee", 10m), await VoidMessage(run));
    }

    public static TheoryData<PayRun> LaterRunsThatCollectNothingForThisRun() =>
    [
        TipRun("PR-0002", 17, Collected("social-security", 20m), status: PayRunStatus.Void),
        TipRun("PR-0002", 17, Collected("social-security", 20m), voids: "PR-0009"),
        TipRun("PR-0002", 17, Collected("social-security", 20m), employeeId: "EMP-002"),
        TipRun("PR-0002", 2, Collected("social-security", 20m)),
    ];

    [Theory]
    [MemberData(nameof(LaterRunsThatCollectNothingForThisRun))]
    public async Task VoidLeavesOutRunsThatCollectedNothingForThisRun(PayRun other)
    {
        var run = TipRun("PR-0001", 3, Short("social-security", 43.53m));
        Company.PayRuns.Add(run);
        Company.PayRuns.Add(other);

        Assert.DoesNotContain("refund it to them", await VoidMessage(run));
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
    [InlineData(PayrollRegion.UnitedStates, "US")]
    [InlineData(PayrollRegion.Canada, "CA")]
    [InlineData(PayrollRegion.India, "IN")]
    public void PayRunEvents_NameTheCountryOfThePayroll(PayrollRegion region, string expected)
    {
        Assert.Equal(expected, PayRunModalsViewModel.TelemetryRegionFor(region));
    }
}
