using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Inventory;

namespace ArgoBooks.Core.Services;

/// <summary>
/// What a purchase order adds to the Balance Sheet's Accounts Payable on a given day: the part of it
/// not yet received or billed by then (docs/Calculations.md §10).
/// </summary>
public static class PurchaseOrderPayable
{
    /// <summary>
    /// The order's payable amount in USD at the end of <paramref name="asOf"/>, at the order's own
    /// rate. A draft or cancelled order, or one placed after that day, owes nothing.
    /// </summary>
    public static decimal OwedUSD(CompanyData data, PurchaseOrder order, DateTime asOf)
    {
        if (order.Status is PurchaseOrderStatus.Draft or PurchaseOrderStatus.Cancelled
            || order.OrderDate.Date > asOf.Date || order.Total <= 0)
            return 0m;

        var bills = data.Expenses.Where(e => e.PurchaseOrderId == order.Id && e.Date.Date <= asOf.Date).ToList();
        decimal owed;
        if (order.LineItems.Count == 0)
        {
            var received = order.Status == PurchaseOrderStatus.Received && UnrecordedReceiptDay(order) <= asOf.Date;
            owed = received || bills.Count > 0 ? 0m : order.Total;
        }
        else
        {
            var received = ReceivedBy(data, order, asOf);
            var billed = bills.SelectMany(e => e.LineItems)
                .Where(l => l.ProductId != null)
                .GroupBy(l => l.ProductId!)
                .ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity));

            owed = 0m;
            foreach (var product in order.LineItems.GroupBy(l => l.ProductId))
            {
                // Units both received and billed are one delivery, so the larger of the two is what is settled.
                var settled = Math.Max(received.GetValueOrDefault(product.Key), billed.GetValueOrDefault(product.Key));
                foreach (var line in product)
                {
                    var taken = Math.Clamp(settled, 0, line.Quantity);
                    settled -= taken;
                    owed += (line.Quantity - taken) * line.UnitCost;
                }
            }

            if (owed > 0 && bills.Count == 0)
                owed += order.ShippingCost;
        }

        return owed >= order.Total ? order.EffectiveTotalUSD : owed * order.EffectiveTotalUSD / order.Total;
    }

    /// <summary>
    /// Units of each product received by the end of <paramref name="asOf"/>, each receipt on the day
    /// it was recorded, as a stock adjustment or on the order. Units with neither, such as an imported
    /// order's, count from <see cref="UnrecordedReceiptDay"/>.
    /// </summary>
    private static Dictionary<string, decimal> ReceivedBy(CompanyData data, PurchaseOrder order, DateTime asOf)
    {
        var byDay = new Dictionary<string, decimal>();
        var recorded = new Dictionary<string, decimal>();
        foreach (var adjustment in InventoryStockService.ReceiptAdjustments(data, order))
        {
            if (data.Inventory.FirstOrDefault(i => i.Id == adjustment.InventoryItemId)?.ProductId is not { } productId)
                continue;

            var units = InventoryValuationService.SignedDelta(adjustment);
            recorded[productId] = recorded.GetValueOrDefault(productId) + units;
            if (LocalDay(adjustment.Timestamp) <= asOf.Date)
                byDay[productId] = byDay.GetValueOrDefault(productId) + units;
        }

        foreach (var product in order.LineItems.GroupBy(l => l.ProductId))
        {
            var unrecorded = product.Sum(l => l.QuantityReceived) - recorded.GetValueOrDefault(product.Key);
            foreach (var receipt in order.UnstockedReceipts.Where(r => r.ProductId == product.Key).OrderBy(r => r.Date))
            {
                if (unrecorded <= 0) break;

                var units = Math.Min(receipt.Quantity, unrecorded);
                unrecorded -= units;
                if (LocalDay(receipt.Date) <= asOf.Date)
                    byDay[product.Key] = byDay.GetValueOrDefault(product.Key) + units;
            }

            if (unrecorded > 0 && UnrecordedReceiptDay(order) <= asOf.Date)
                byDay[product.Key] = byDay.GetValueOrDefault(product.Key) + unrecorded;
        }

        return byDay;
    }

    /// <summary>
    /// The day units received without a receipt record count from: the order's expected delivery date,
    /// or its order date when it has none. Its last change is no guide, as an import or the sample company sets it.
    /// </summary>
    private static DateTime UnrecordedReceiptDay(PurchaseOrder order) =>
        order.ExpectedDeliveryDate != default ? order.ExpectedDeliveryDate.Date : order.OrderDate.Date;

    // Record times are stamped in UTC, but the as-of date is a local day.
    private static DateTime LocalDay(DateTime stamp) =>
        (stamp.Kind == DateTimeKind.Utc ? stamp.ToLocalTime() : stamp).Date;
}
