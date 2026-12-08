using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services;

/// <summary>
/// Cost of goods sold, and expenses with tracked stock purchases taken out. Profit subtracts both
/// in place of all expenses. See docs/Calculations.md §14.
/// </summary>
public static class CostOfGoodsAggregator
{
    /// <summary>What the tracked stock on this sale cost, in USD, as saved on its lines.</summary>
    public static decimal CostOfGoodsSoldUSD(Transaction transaction) =>
        transaction.IsPendingConversion ? 0 : transaction.LineItems.Sum(li => li.CostOfGoodsUSD ?? 0);

    /// <summary>
    /// The part of an expense that bought tracked stock, in USD: those lines' pre-tax amounts, less
    /// their share of the purchase's discount, at the expense's own rate. Tax, shipping and fees on
    /// the expense stay expenses.
    /// </summary>
    public static decimal StockPurchaseUSD(Expense expense)
    {
        if (expense.IsPendingConversion || expense.Total == 0)
            return 0;

        var stockNative = expense.LineItems.Where(li => li.IsStockPurchase).Sum(li => LineCost(expense, expense.LineItems, li));
        if (stockNative == 0)
            return 0;

        // A supplier credit is an expense below zero, so its stock part is below zero too.
        var stockUSD = Math.Sign(expense.Total) * stockNative * Math.Abs(expense.EffectiveTotalUSD / expense.Total);
        if (!expense.StockCostAfterDiscount)
            return expense.Total < 0 ? Math.Max(stockUSD, expense.EffectiveTotalUSD) : Math.Min(stockUSD, expense.EffectiveTotalUSD);

        var preTaxUSD = expense.EffectiveSubtotalUSD;
        return expense.Total < 0
            ? Math.Min(0, Math.Max(stockUSD, preTaxUSD))
            : Math.Max(0, Math.Min(stockUSD, preTaxUSD));
    }

    /// <summary>
    /// What a purchase line cost before tax, in the purchase's currency: its subtotal less its share
    /// of the purchase-wide discount, which is spread over <paramref name="lines"/> by their subtotals.
    /// A purchase without <see cref="Expense.StockCostAfterDiscount"/> costs the line at its subtotal.
    /// </summary>
    public static decimal LineCost(Transaction purchase, IReadOnlyList<LineItem> lines, LineItem line)
    {
        var linesSubtotal = lines.Sum(l => l.Subtotal);
        if (purchase is not Expense { StockCostAfterDiscount: true } || purchase.Discount == 0 || linesSubtotal == 0)
            return line.Subtotal;
        return Math.Max(0, line.Subtotal - purchase.Discount * line.Subtotal / linesSubtotal);
    }

    /// <summary>
    /// What one unit on a purchase line cost, in the purchase's currency, as a product's cost price
    /// records it: after the line's share of the discount on a purchase that costs its stock that way.
    /// </summary>
    public static decimal UnitCostPrice(Transaction purchase, IReadOnlyList<LineItem> lines, LineItem line) =>
        purchase is Expense { StockCostAfterDiscount: true } && line.Quantity > 0
            ? LineCost(purchase, lines, line) / line.Quantity
            : line.UnitPrice;

    /// <summary>What an expense cost the business, less any tracked stock it bought and the tax <paramref name="rule"/> claims back, in USD.</summary>
    public static decimal OperatingExpenseUSD(Expense expense, PurchaseTaxRule rule) =>
        PurchaseTax.CostUSD(expense, rule) - StockPurchaseUSD(expense);

    /// <summary>The paid expenses in the range, without tracked stock, as the dashboard's profit counts them.</summary>
    public static decimal SumOperatingExpensesUSD(IEnumerable<Expense> expenses, DateTime start, DateTime end, PurchaseTaxRule rule) =>
        expenses
            .Where(e => e.IsPaid && e.Date >= start && e.Date <= end)
            .Sum(e => OperatingExpenseUSD(e, rule));

    public static decimal SumOperatingExpensesDisplay(
        IEnumerable<Expense> expenses, DateTime start, DateTime end, PurchaseTaxRule rule, Func<decimal, DateTime, decimal> toDisplay) =>
        expenses
            .Where(e => e.IsPaid && e.Date >= start && e.Date <= end)
            .Sum(e => toDisplay(OperatingExpenseUSD(e, rule), e.Date));

    /// <summary>
    /// Cost of goods sold on sales dated in the range. <paramref name="collectedOnly"/> matches the
    /// revenue it is set against: paid-only on the dashboard, every sale on formal reports.
    /// </summary>
    public static decimal SumCostOfGoodsSoldUSD(
        IEnumerable<Revenue> revenues, DateTime start, DateTime end, bool collectedOnly) =>
        InRange(revenues, start, end, collectedOnly).Sum(CostOfGoodsSoldUSD);

    public static decimal SumCostOfGoodsSoldDisplay(
        IEnumerable<Revenue> revenues, DateTime start, DateTime end, bool collectedOnly,
        Func<decimal, DateTime, decimal> toDisplay) =>
        InRange(revenues, start, end, collectedOnly).Sum(r => toDisplay(CostOfGoodsSoldUSD(r), r.Date));

    /// <summary>
    /// Whether a sale dated in the range is still waiting for its stock's cost (docs/Calculations.md
    /// §14). Its cost of goods sold counts as 0 until then, so a profit figure that subtracts it
    /// isn't known yet and shows Pending, as a figure waiting on an exchange rate does.
    /// </summary>
    public static bool IsCostOfGoodsPending(
        IEnumerable<Revenue> revenues, DateTime start, DateTime end, bool collectedOnly) =>
        IsCostOfGoodsPending(InRange(revenues, start, end, collectedOnly));

    /// <summary>
    /// Whether the change in profit against the previous period can't be worked out yet: a paid sale
    /// in either period is still waiting for its stock's cost, so that period's profit reads high.
    /// </summary>
    public static bool IsProfitChangePending(
        IEnumerable<Revenue> revenues, DateTime start, DateTime end, DateTime previousStart, DateTime previousEnd) =>
        IsCostOfGoodsPending(revenues, start, end, collectedOnly: true)
        || IsCostOfGoodsPending(revenues, previousStart, previousEnd, collectedOnly: true);

    /// <inheritdoc cref="IsCostOfGoodsPending(IEnumerable{Revenue}, DateTime, DateTime, bool)"/>
    public static bool IsCostOfGoodsPending(IEnumerable<Revenue> sales) =>
        sales.Any(r => r.LineItems.Any(li => li.IsCostOfGoodsPending));

    /// <summary>
    /// What sold goods put back in stock by returns dated in the range had cost, in USD by return day, which
    /// comes off cost of goods sold (docs/Calculations.md §14). <paramref name="collectedOnly"/> keeps only
    /// returns of paid sales, as the dashboard counts only their cost of goods sold to begin with.
    /// </summary>
    public static Dictionary<DateTime, decimal> ReturnedCostByDayUSD(CompanyData data, DateTime start, DateTime end, bool collectedOnly)
    {
        var sales = data.Revenues.ToDictionary(r => r.Id);
        return data.Returns
            .Where(r => r.ReturnType != "Expense" && r.Status == ReturnStatus.Completed && r.CostOfGoodsReturnedUSD != 0
                        && r.ReturnDate >= start && r.ReturnDate <= end
                        && (!collectedOnly || sales.TryGetValue(r.OriginalTransactionId, out var sale) && RevenueAggregator.IsCollected(sale)))
            .GroupBy(r => r.ReturnDate.Date)
            .ToDictionary(g => g.Key, g => g.Sum(r => r.CostOfGoodsReturnedUSD));
    }

    public static decimal ReturnedCostUSD(CompanyData data, DateTime start, DateTime end, bool collectedOnly) =>
        ReturnedCostByDayUSD(data, start, end, collectedOnly).Values.Sum();

    public static decimal ReturnedCostDisplay(
        CompanyData data, DateTime start, DateTime end, bool collectedOnly, Func<decimal, DateTime, decimal> toDisplay) =>
        ReturnedCostByDayUSD(data, start, end, collectedOnly).Sum(kv => toDisplay(kv.Value, kv.Key));

    private static IEnumerable<Revenue> InRange(
        IEnumerable<Revenue> revenues, DateTime start, DateTime end, bool collectedOnly)
    {
        var inRange = revenues.Where(r => r.Date >= start && r.Date <= end);
        return collectedOnly ? inRange.Where(RevenueAggregator.IsCollected) : inRange;
    }
}
