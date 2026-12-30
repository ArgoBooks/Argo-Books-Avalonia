using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Shared.Sync.V2;
using Xunit;

namespace ArgoBooks.Tests.Mobile.V2;

/// <summary>What the phone's copy of the books says about pay runs.</summary>
public class SnapshotBuilderV2PayrollTests
{
    private static CompanyData Company()
    {
        var data = new CompanyData();
        data.Settings.Localization.Currency = "CAD";
        data.Settings.Company.Name = "Payroll Co";
        data.Settings.Company.Country = "Canada";
        data.Settings.Company.ProvinceState = "ON";
        return data;
    }

    private static PhoneSnapshot Build(CompanyData data) =>
        SnapshotBuilderV2.Build(data, SnapshotV2TestSupport.Context(SalesTaxRulesService.BuiltInOnly()));

    [Fact]
    public void AVoidedRunsReversal_IsMarkedAsAReversal()
    {
        var data = Company();
        var run = new PayRun
        {
            Id = "PR-1", PayDate = DateTime.Today, PeriodStart = DateTime.Today.AddDays(-13), PeriodEnd = DateTime.Today,
            Status = PayRunStatus.Approved,
            Lines = [new PayRunLine { EmployeeId = "EMP-1", EmployeeName = "Pat", GrossPay = 1000m, NetPay = 800m }]
        };
        data.PayRuns.Add(run);
        var reversal = new PayrollService().Void(data, run);

        var runs = Build(data).Lists.PayRuns;

        Assert.Equal("Void", Assert.Single(runs, r => r.Id == "PR-1").Status);
        var shown = Assert.Single(runs, r => r.Id == reversal!.Id);
        Assert.Equal("Reversal", shown.Status);
        Assert.Equal(-800m, shown.TotalNetPay);
    }
}
