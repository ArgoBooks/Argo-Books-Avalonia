using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services;

/// <summary>The dashboard cards' figures in a currency the caller names, so the desktop's cards and the phone show the same numbers.</summary>
public static class DashboardFigures
{
    /// <summary>Converts a USD amount to <paramref name="currency"/> at the exact rate for <paramref name="date"/>; false while that rate isn't known.</summary>
    public static bool TryFromUSD(decimal amountUSD, string currency, DateTime date, out decimal amount)
    {
        // With no rate service, as in tests and tools, every amount stays in USD.
        var rates = ExchangeRateService.Instance;
        if (rates == null)
        {
            amount = amountUSD;
            return true;
        }
        return rates.TryConvertFromUSD(amountUSD, currency, date, out amount);
    }

    /// <summary>Runs <paramref name="compute"/> with a converter to <paramref name="currency"/> at each amount's own date, and returns false when any of those rates is missing.</summary>
    public static bool TryCompute<T>(string currency, Func<Func<decimal, DateTime, decimal>, T> compute, out T result)
    {
        var complete = true;
        result = compute((amountUSD, date) =>
        {
            if (TryFromUSD(amountUSD, currency, date, out var converted))
                return converted;
            complete = false;
            return amountUSD;
        });
        return complete;
    }

    /// <summary>Sums items in <paramref name="currency"/>, an item already in it at its own amount and any other converted at its date; false when a rate is missing, with the USD amount counted in its place.</summary>
    public static bool TrySum<T>(
        IEnumerable<T> items, string currency, Func<T, decimal> originalAmount, Func<T, string> originalCurrency,
        Func<T, decimal> amountUSD, Func<T, DateTime> date, out decimal total)
    {
        total = 0m;
        var complete = true;
        foreach (var item in items)
        {
            // An amount already in the currency is used as it is, so it never waits for a rate.
            if (string.Equals(currency, originalCurrency(item), StringComparison.OrdinalIgnoreCase))
            {
                if (!IsPendingConversion(item))
                    total += originalAmount(item);
                continue;
            }
            var usd = amountUSD(item);
            if (TryFromUSD(usd, currency, date(item), out var amount))
                total += amount;
            else
            {
                total += usd;
                complete = false;
            }
        }
        return complete;
    }

    /// <summary>Whether a record's USD amounts are still waiting for the rate of the day it was recorded.</summary>
    public static bool IsPendingConversion(object? item) => item switch
    {
        Transaction t => t.IsPendingConversion,
        Invoice i => i.IsPendingConversion,
        Payment p => p.IsPendingConversion,
        PurchaseOrder o => o.IsPendingConversion,
        _ => false
    };

    /// <summary>Total Revenue: money collected less refunds, tax included, or null while a rate is missing.</summary>
    public static decimal? Revenue(CompanyData data, DateTime start, DateTime end, string currency)
    {
        var refunds = RefundAggregator.ForPaidSales(data);
        if (RevenueAggregator.AnyCollectedWaiting(data.Revenues, start, end) || RefundAggregator.AnyRefundWaiting(refunds, start, end))
            return null;
        return TryCompute(currency, convert =>
            RevenueAggregator.SumCollectedRevenueDisplay(data.Revenues, start, end, convert)
            - RefundAggregator.GetRefundedInDateRangeDisplay(refunds, start, end, convert), out var total) ? total : null;
    }

    /// <summary>Total Expenses: every paid expense, tax included, or null while a rate is missing.</summary>
    public static decimal? Expenses(CompanyData data, DateTime start, DateTime end, string currency)
    {
        if (ExpenseAggregator.AnyWaiting(data.Expenses, start, end))
            return null;
        return TryCompute(currency, convert => ExpenseAggregator.SumExpensesDisplay(data.Expenses, start, end, convert), out var total)
            ? total : null;
    }

    /// <summary>Net Profit, before tax and after the cost of goods sold, or null while a rate or a sold item's cost is missing.</summary>
    public static decimal? NetProfit(CompanyData data, DateTime start, DateTime end, string currency)
    {
        if (CostOfGoodsAggregator.IsCostOfGoodsPending(data.Revenues, start, end, collectedOnly: true)
            || RevenueAggregator.AnyCollectedWaiting(data.Revenues, start, end)
            || ExpenseAggregator.AnyWaiting(data.Expenses, start, end)
            || RefundAggregator.AnyRefundWaiting(RefundAggregator.ForPaidSales(data), start, end)
            || ProfitCalculator.AnyAssetSaleWaiting(data.Assets, start, end))
            return null;
        return TryCompute(currency, convert => ProfitCalculator.CalculateNetProfitDisplay(data, start, end, convert), out var profit)
            ? profit : null;
    }

    /// <summary>Total Revenue in USD, which the change against the previous period is worked out from.</summary>
    public static decimal RevenueUSD(CompanyData data, DateTime start, DateTime end) =>
        RevenueAggregator.SumCollectedRevenueUSD(data.Revenues, start, end)
        - RefundAggregator.GetRefundedInDateRangeUSD(RefundAggregator.ForPaidSales(data), start, end);

    public static decimal ExpensesUSD(CompanyData data, DateTime start, DateTime end) =>
        ExpenseAggregator.SumExpensesUSD(data.Expenses, start, end);

    public static decimal NetProfitUSD(CompanyData data, DateTime start, DateTime end) =>
        ProfitCalculator.CalculateNetProfitUSD(data, start, end);

    /// <summary>The Total Revenue card's percent change against the previous period, or null where the card shows none.</summary>
    public static double? RevenueChange(CompanyData data, DateTime start, DateTime end, DateTime previousStart, DateTime previousEnd) =>
        CanCompare(data, previousStart)
            ? PercentageChange(RevenueUSD(data, previousStart, previousEnd), RevenueUSD(data, start, end))
            : null;

    public static double? ExpensesChange(CompanyData data, DateTime start, DateTime end, DateTime previousStart, DateTime previousEnd) =>
        CanCompare(data, previousStart)
            ? PercentageChange(ExpensesUSD(data, previousStart, previousEnd), ExpensesUSD(data, start, end))
            : null;

    /// <summary>The Net Profit card's percent change, which it leaves out while a sale in either period waits for its stock's cost, since that profit reads high.</summary>
    public static double? NetProfitChange(CompanyData data, DateTime start, DateTime end, DateTime previousStart, DateTime previousEnd) =>
        CanCompare(data, previousStart)
        && !CostOfGoodsAggregator.IsProfitChangePending(data.Revenues, start, end, previousStart, previousEnd)
            ? PercentageChange(NetProfitUSD(data, previousStart, previousEnd), NetProfitUSD(data, start, end))
            : null;

    private static bool CanCompare(CompanyData data, DateTime previousStart) =>
        previousStart != DateTime.MinValue && HasSufficientPriorData(data, previousStart);

    /// <summary>Whether the company has records from the start of the previous period, without which a change would compare with nothing.</summary>
    public static bool HasSufficientPriorData(CompanyData data, DateTime previousStart)
    {
        var earliestRevenue = data.Revenues.Count > 0 ? data.Revenues.Min(r => r.Date) : DateTime.MaxValue;
        var earliestExpense = data.Expenses.Count > 0 ? data.Expenses.Min(e => e.Date) : DateTime.MaxValue;
        var earliestDate = earliestRevenue < earliestExpense ? earliestRevenue : earliestExpense;
        return earliestDate != DateTime.MaxValue && earliestDate <= previousStart;
    }

    /// <summary>The change as a percent of the previous figure, or null when that was zero.</summary>
    public static double? PercentageChange(decimal previous, decimal current)
    {
        if (previous == 0) return null;
        // Over the size of the previous figure, so going from a loss to a profit reads as a rise.
        return (double)((current - previous) / Math.Abs(previous) * 100);
    }

    /// <summary>The Outstanding Invoices card's invoices: sent, not paid, cancelled or written off, and still owing at least a cent.</summary>
    public static List<Invoice> OutstandingInvoices(CompanyData data) => data.Invoices
        .Where(i => i.Status != InvoiceStatus.Paid
                    && i.Status != InvoiceStatus.Cancelled
                    && i.Status != InvoiceStatus.WrittenOff
                    && i.Status != InvoiceStatus.Draft
                    // A refunded invoice is not Paid by status but owes nothing.
                    && Math.Round(i.Balance, 2, MidpointRounding.AwayFromZero) > 0)
        .ToList();

    /// <summary>The Overdue Invoices card's invoices.</summary>
    public static List<Invoice> OverdueInvoices(CompanyData data) => data.Invoices.Where(i => i.IsOverdue).ToList();

    /// <summary>What <paramref name="invoices"/> still owe in <paramref name="currency"/>, each balance converted at its issue date, or null while a rate is missing.</summary>
    public static decimal? Balances(IEnumerable<Invoice> invoices, string currency) =>
        TrySum(invoices, currency, i => i.Balance, i => i.OriginalCurrency, i => i.BalanceUSD, i => i.IssueDate, out var total)
            ? total : null;

    /// <summary>The Inventory Value card: stock on hand valued at <paramref name="today"/>'s rate, or null while a stock record holding stock waits for its cost's rate.</summary>
    public static decimal? StockValue(IEnumerable<InventoryItem> items, string currency, DateTime today)
    {
        var list = items as IReadOnlyCollection<InventoryItem> ?? items.ToList();
        if (list.Any(i => i.IsPendingConversion && i.InStock != 0))
            return null;
        return TryFromUSD(list.Sum(i => i.TotalValue), currency, today, out var value) ? value : null;
    }

    /// <summary>Stock records at or below their reorder point that still hold some stock, as the Inventory Value card counts them.</summary>
    public static int LowStockCount(IEnumerable<InventoryItem> items) => items.Count(i => i.InStock <= i.ReorderPoint && i.InStock > 0);
}
