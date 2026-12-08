using System.Reflection;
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
}
