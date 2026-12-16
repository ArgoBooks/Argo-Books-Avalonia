using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Services;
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
}
