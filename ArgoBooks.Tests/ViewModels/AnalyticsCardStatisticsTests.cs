using System.Reflection;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// The Analytics page's Returns and Customers cards.
/// </summary>
public class AnalyticsCardStatisticsTests : ModalViewModelTestBase
{
    private static readonly DateTime PeriodStart = new(2024, 1, 1);
    private static readonly DateTime PeriodLastDay = new(2024, 12, 31);

    public AnalyticsCardStatisticsTests()
    {
        UseNoExchangeRates();
        ChartSettingsService.Instance.StartDate = PeriodStart;
        ChartSettingsService.Instance.EndDate = PeriodLastDay.AddDays(1).AddTicks(-1);
    }

    // A return to a supplier is money coming back, so it is neither a customer return nor a cost.
    [Fact]
    public void LoadReturnsStatistics_LeavesOutReturnsToSuppliers()
    {
        Company.Returns.Add(new Return { Id = "RET-1", ReturnDate = new DateTime(2024, 6, 1), RefundAmount = 40m });
        Company.Returns.Add(new Return { Id = "RET-2", ReturnDate = new DateTime(2024, 6, 2), RefundAmount = 90m, ReturnType = "Expense" });

        var vm = Load("LoadReturnsStatistics");

        Assert.Equal(1.ToString("N0"), vm.TotalReturns);
        Assert.Equal(CurrencyService.Format(40m), vm.ReturnsFinancialImpact);
    }

    private AnalyticsPageViewModel Load(string method)
    {
        var vm = new AnalyticsPageViewModel();
        try
        {
            typeof(AnalyticsPageViewModel).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(vm, [Company]);
        }
        finally
        {
            vm.Cleanup();
        }
        return vm;
    }
}
