using ArgoBooks.Mobile.UI;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.Platform.Fakes;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Xunit;

namespace ArgoBooks.Mobile.Tests.Features.Home;

// Home reads the shared display settings, the clock and preferences, so its tests run one at a time.
[CollectionDefinition("Home", DisableParallelization = true)]
public sealed class HomeCollection;

/// <summary>Small books built in code for the Home tests: a Canadian bakery on 23 December 2026.</summary>
internal static class HomeTestBooks
{
    public const string CompanyUid = "co-1";

    public static readonly DateOnly Today = new(2026, 12, 23);

    // Noon in UTC is still 23 December in every time zone the tests could run in.
    public static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    public static void UseTestApp()
    {
        UiThread.Post = action => action();
        MobileApp.UsePlatform(FakePlatform.Create());
        MobileApp.Clock = new FixedClock(Now);
        DisplaySettings.Current.HideAmounts = false;
    }

    public static PhoneSnapshot Make()
    {
        var books = new PhoneSnapshot
        {
            LineageId = "lineage-1",
            Revision = 4,
            GeneratedAt = Now.UtcDateTime,
            Today = Today,
            Company = new SnapCompany
            {
                Uid = CompanyUid,
                Name = "Maple Bakery",
                Currency = new SnapCurrency { Code = "CAD", Symbol = "$" },
                Features = new SnapFeatures { Mileage = true }
            }
        };
        books.Figures.Periods.AddRange(
        [
            Period(SnapPeriodKeys.LastMonth, new(2026, 11, 1), new(2026, 11, 30), 7360m, 9875m, -0.38m,
                new SnapPeriodTotals { From = new(2026, 10, 1), To = new(2026, 10, 31) }, -56, 26, -123.78),
            Period(SnapPeriodKeys.ThisMonth, new(2026, 12, 1), new(2026, 12, 23), 12192m, 9867m, 0.19m,
                new SnapPeriodTotals { From = new(2026, 11, 1), To = new(2026, 11, 23) }, 215, 42, 178.59),
            Period(SnapPeriodKeys.ThisYear, new(2026, 1, 1), new(2026, 12, 23), 120000m, 93070m, 0.22m, null, null, null, null)
        ]);
        for (var month = 1; month <= 12; month++)
            books.Figures.CashFlow.Add(new SnapCashFlowMonth { Month = $"2026-{month:00}", MoneyIn = 1000m * month, MoneyOut = 500m * month });
        books.Figures.Receivables = new SnapReceivables
        {
            Outstanding = 900m, OutstandingCount = 3, Overdue = 600m, OverdueCount = 2,
            Aging = new SnapAging { Current = 300m, Days1To30 = 200m, Over90 = 400m, Total = 900m }
        };
        books.Lists.Invoices.AddRange(
        [
            Invoice("inv-1", "INV-2025-013", "Robert Kim", new(2026, 7, 1), 5389.57m, overdue: true),
            Invoice("inv-2", "INV-2025-023", "Kevin Lee", new(2026, 11, 10), 210.43m, overdue: true),
            Invoice("inv-3", "INV-2025-025", "Amanda Foster", new(2026, 12, 21), 300m, overdue: false)
        ]);
        books.Lists.Transactions.AddRange(
        [
            Transaction("t-1", SnapTransactionKind.Expense, new(2026, 12, 22), "Staples", "Office Supplies", 84.20m),
            Transaction("t-2", SnapTransactionKind.Revenue, new(2026, 12, 20), "Robert Kim", "Consulting", 2848.01m),
            Transaction("t-3", SnapTransactionKind.Expense, new(2026, 12, 19), "Shell", "Fuel", 84.99m),
            Transaction("t-4", SnapTransactionKind.Expense, new(2026, 12, 2), "Robert Smith", "Repairs", 120m)
        ]);
        books.Lists.Customers.AddRange(
        [
            new SnapCustomer { Id = "c-1", Name = "Robert Kim", CompanyName = "Kim Medical Practice", Balance = 5389.57m },
            new SnapCustomer { Id = "c-2", Name = "Kevin Lee", Balance = 210.43m }
        ]);
        return books;
    }

    public static SnapPeriod Period(string key, DateOnly from, DateOnly to, decimal revenue, decimal expenses, decimal? margin,
        SnapPeriodTotals? previous, double? revenueChange, double? expensesChange, double? profitChange) => new()
    {
        Key = key,
        Label = key,
        From = from,
        To = to,
        Revenue = revenue,
        Expenses = expenses,
        NetProfit = revenue - expenses,
        Margin = margin,
        Previous = previous,
        Change = new SnapPeriodChange { Revenue = revenueChange, Expenses = expensesChange, NetProfit = profitChange }
    };

    public static SnapInvoice Invoice(string id, string number, string customer, DateOnly issued, decimal total, bool overdue) => new()
    {
        Id = id,
        Number = number,
        CustomerName = customer,
        IssueDate = issued,
        DueDate = issued.AddDays(30),
        Total = total,
        Balance = total,
        IsOpen = true,
        IsOverdue = overdue,
        StatusLabel = overdue ? "OVERDUE" : "Sent",
        Currency = "CAD",
        OriginalTotal = total
    };

    public static SnapTransaction Transaction(string id, SnapTransactionKind kind, DateOnly date, string who, string category, decimal total) => new()
    {
        Id = id,
        Kind = kind,
        Date = date,
        CounterpartyName = who,
        CategoryName = category,
        Total = total,
        Currency = "CAD",
        OriginalTotal = total
    };

    public static PendingItem Pending(string id, string kind, PendingState state, string title = "", decimal? amount = null, string? source = null,
        DateTime? created = null, string? error = null, bool waitingForComputer = false) => new()
    {
        Id = id,
        CompanyUid = CompanyUid,
        Kind = kind,
        State = state,
        Title = title,
        Amount = amount,
        Source = source,
        CreatedAt = created ?? Now.UtcDateTime.AddMinutes(-10),
        UpdatedAt = created ?? Now.UtcDateTime.AddMinutes(-10),
        Error = error,
        WaitingForComputerUpdate = waitingForComputer
    };

    public static SyncStatus Fresh(bool online = true) => new()
    {
        Online = online,
        BooksUpdatedAt = Now.UtcDateTime.AddMinutes(-4),
        LastRefreshAt = Now.UtcDateTime.AddMinutes(-4),
        SnapshotGeneratedAt = Now.UtcDateTime.AddMinutes(-4),
        ComputerLastSeenAt = Now.UtcDateTime.AddMinutes(-4),
        AsOf = Now.UtcDateTime
    };
}
