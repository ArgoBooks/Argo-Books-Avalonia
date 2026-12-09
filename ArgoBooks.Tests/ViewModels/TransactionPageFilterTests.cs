using System.Reflection;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// The filters on the Expenses and Revenue pages, set as the filter form sets them.
/// </summary>
public class TransactionPageFilterTests : ModalViewModelTestBase
{
    // The pages take their filters from the form through the app shell, which tests don't build.
    private static void Refilter(object page, string method) =>
        page.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);

    private static List<string> Ids(ExpensesPageViewModel page) => [.. page.Expenses.Select(e => e.Id).Order()];

    private static List<string> Ids(RevenuePageViewModel page) => [.. page.Revenue.Select(r => r.Id).Order()];

    [Fact]
    public void TheDateRange_IncludesRecordsMadeLaterOnItsLastDay()
    {
        Company.Settings.Localization.Currency = "USD";
        Company.Expenses.Add(new Expense { Id = "E1", Date = new DateTime(2026, 3, 1, 9, 0, 0), OriginalCurrency = "USD", Total = 10m });
        Company.Expenses.Add(new Expense { Id = "E2", Date = new DateTime(2026, 3, 2, 15, 30, 0), OriginalCurrency = "USD", Total = 10m });
        Company.Revenues.Add(new Revenue { Id = "R1", Date = new DateTime(2026, 3, 1, 9, 0, 0), OriginalCurrency = "USD", Total = 10m });
        Company.Revenues.Add(new Revenue { Id = "R2", Date = new DateTime(2026, 3, 2, 15, 30, 0), OriginalCurrency = "USD", Total = 10m });
        var from = new DateTimeOffset(new DateTime(2026, 3, 1, 12, 0, 0));
        var to = new DateTimeOffset(new DateTime(2026, 3, 2));

        var expenses = new ExpensesPageViewModel { FilterDateFrom = from, FilterDateTo = to };
        Refilter(expenses, "FilterExpenses");
        var revenue = new RevenuePageViewModel { FilterDateFrom = from, FilterDateTo = to };
        Refilter(revenue, "FilterRevenue");

        Assert.Equal(["E1", "E2"], Ids(expenses));
        Assert.Equal(["R1", "R2"], Ids(revenue));
        expenses.Cleanup();
        revenue.Cleanup();
    }

    [Fact]
    public void TheStatusFilter_MatchesTheStatusEachRowShows()
    {
        Company.Settings.Localization.Currency = "USD";
        Company.Expenses.Add(new Expense { Id = "E1", Date = new DateTime(2026, 3, 1), OriginalCurrency = "EUR", Total = 10m, IsPendingConversion = true });
        Company.Expenses.Add(new Expense { Id = "E2", Date = new DateTime(2026, 3, 1), OriginalCurrency = "USD", Total = 10m });
        Company.Revenues.Add(new Revenue { Id = "R1", Date = new DateTime(2026, 3, 1), OriginalCurrency = "USD", Total = 10m, PaymentStatus = RevenuePaymentStatus.Unpaid });
        Company.Revenues.Add(new Revenue { Id = "R2", Date = new DateTime(2026, 3, 1), OriginalCurrency = "USD", Total = 10m, PaymentStatus = RevenuePaymentStatus.Paid });

        var expenses = new ExpensesPageViewModel { FilterStatus = "Pending" };
        Refilter(expenses, "FilterExpenses");
        var revenue = new RevenuePageViewModel { FilterStatus = "Unpaid" };
        Refilter(revenue, "FilterRevenue");

        Assert.Equal(["E1"], Ids(expenses));
        Assert.Equal(["R1"], Ids(revenue));
        Assert.Equal(["Unpaid", "Overdue", "Pending"], new ExpenseModalsViewModel().StatusFilterOptions.Intersect(["Unpaid", "Overdue", "Pending", "Cancelled"]));
        Assert.Equal(["Unpaid", "Partially Refunded", "Refunded", "Pending"], new RevenueModalsViewModel().StatusFilterOptions.Intersect(["Unpaid", "Partially Refunded", "Refunded", "Pending", "Overdue", "Cancelled"]));
        expenses.Cleanup();
        revenue.Cleanup();
    }

    [Fact]
    public void APartlyRefundedSaleInAnotherCurrency_ShowsAndFiltersWhatIsLeft()
    {
        Company.Settings.Localization.Currency = "USD";
        Company.Revenues.Add(new Revenue
        {
            Id = "R1", Date = new DateTime(2026, 3, 1), OriginalCurrency = "EUR", Total = 100m, TotalUSD = 120m,
            InvoiceId = "INV-1", PaymentStatus = RevenuePaymentStatus.Paid
        });
        Company.Payments.Add(new Payment { Id = "PAY-1", InvoiceId = "INV-1", Amount = -40m, IsRefund = true, Date = new DateTime(2026, 3, 5) });

        var revenue = new RevenuePageViewModel { FilterAmountMax = "70" };
        Refilter(revenue, "FilterRevenue");

        var row = Assert.Single(revenue.Revenue);
        Assert.Equal(60m, row.Total);
        Assert.Equal(72m, row.TotalUSD);
        revenue.Cleanup();
    }

    [Fact]
    public void TheCategoryFilter_FindsARecordByAnyOfItsLines()
    {
        Company.Settings.Localization.Currency = "USD";
        Company.Products.Add(new Product { Id = "P1", Name = "Paper", CategoryId = "CAT-1" });
        Company.Products.Add(new Product { Id = "P2", Name = "Toner", CategoryId = "CAT-2" });
        List<LineItem> Lines() => [new LineItem { ProductId = "P1", Quantity = 1, UnitPrice = 5m }, new LineItem { ProductId = "P2", Quantity = 1, UnitPrice = 5m }];
        Company.Expenses.Add(new Expense { Id = "E1", Date = new DateTime(2026, 3, 1), OriginalCurrency = "USD", Total = 10m, LineItems = Lines() });
        Company.Revenues.Add(new Revenue { Id = "R1", Date = new DateTime(2026, 3, 1), OriginalCurrency = "USD", Total = 10m, LineItems = Lines() });

        var expenses = new ExpensesPageViewModel { FilterCategoryId = "CAT-2" };
        Refilter(expenses, "FilterExpenses");
        var revenue = new RevenuePageViewModel { FilterCategoryId = "CAT-2" };
        Refilter(revenue, "FilterRevenue");

        Assert.Equal(["E1"], Ids(expenses));
        Assert.Equal(["R1"], Ids(revenue));
        expenses.Cleanup();
        revenue.Cleanup();
    }
}
