using System.Reflection;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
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

    // Sales with no customer are walk-ins, so they are neither one more customer nor part of what customers spend.
    [Fact]
    public void LoadCustomerStatistics_LeavesOutWalkInSales()
    {
        Company.Revenues.Add(Sale("REV-1", "CUS-1", 100m));
        Company.Revenues.Add(Sale("REV-2", "CUS-2", 300m));
        Company.Revenues.Add(Sale("REV-3", null, 1000m));
        Company.Revenues.Add(Sale("REV-4", "", 1000m));

        var vm = Load("LoadCustomerStatistics");

        Assert.Equal(CurrencyService.Format(200m), vm.AvgCustomerValue);
    }

    // Customers are stamped in UTC, so one added late on the period's last local day or early on its first still counts.
    [Fact]
    public void LoadCustomerStatistics_CountsNewCustomersByTheLocalDayTheyWereAdded()
    {
        Company.Customers.Add(new Customer { Id = "CUS-1", CreatedAt = PeriodStart.AddMinutes(30).ToUniversalTime() });
        Company.Customers.Add(new Customer { Id = "CUS-2", CreatedAt = PeriodLastDay.AddHours(23.5).ToUniversalTime() });

        var vm = Load("LoadCustomerStatistics");

        Assert.Equal(2.ToString("N0"), vm.NewCustomers);
    }

    private static Revenue Sale(string id, string? customerId, decimal total) => new()
    {
        Id = id, CustomerId = customerId, Date = new DateTime(2024, 6, 1), OriginalCurrency = "USD",
        Subtotal = total, Total = total, TotalUSD = total, PaymentStatus = RevenuePaymentStatus.Paid
    };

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
