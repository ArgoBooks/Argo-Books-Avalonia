using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services;

/// <summary>Receipts drawn from a few of the sample company's purchases, drawn again whenever its dates move because the date is printed on them.</summary>
public static class SampleReceipts
{
    private const string FilePrefix = "sample-receipt-";
    private const int Count = 6;

    private static readonly string[] Times = ["9:42 AM", "11:05 AM", "1:18 PM", "2:51 PM", "3:37 PM", "4:12 PM"];

    /// <summary>Attaches a receipt to the newest purchase from each of a few suppliers, replacing any receipts this attached before.</summary>
    public static void Attach(CompanyData data)
    {
        var earlierIds = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var old in data.Receipts.Where(IsSample).ToList())
        {
            data.Receipts.Remove(old);
            earlierIds[old.TransactionId] = old.Id;
            foreach (var expense in data.Expenses.Where(e => e.ReceiptId == old.Id))
                expense.ReceiptId = null;
        }

        var ids = new IdGenerator(data);
        var suppliers = new HashSet<string>(StringComparer.Ordinal);
        var attached = 0;
        foreach (var expense in data.Expenses.OrderByDescending(e => e.Date).ThenByDescending(e => e.Id, StringComparer.Ordinal))
        {
            if (attached == Count) break;
            if (expense.SupplierId is not { } supplierId || suppliers.Contains(supplierId)) continue;
            if (!expense.IsPaid || expense.RecurringScheduleId != null || expense.ReceiptId != null) continue;
            if (data.Suppliers.FirstOrDefault(s => s.Id == supplierId) is not { } supplier) continue;
            if (ContentFor(data, expense, supplier.Name, supplier.Address, Times[attached]) is not { } content) continue;
            if (ReceiptImage.TryDraw(content) is not { } image) continue;

            var receipt = new Receipt
            {
                // A redrawn receipt keeps its number, so the sample's receipts aren't renumbered every day.
                Id = earlierIds.TryGetValue(expense.Id, out var earlierId) ? earlierId : ids.NextReceiptId(),
                TransactionId = expense.Id,
                TransactionType = "Expense",
                FileName = $"{FilePrefix}{expense.Id}.png",
                FileType = "image/png",
                FileSize = image.Length,
                Amount = expense.Total,
                Date = expense.Date,
                Supplier = supplier.Name,
                FileData = Convert.ToBase64String(image),
                CreatedAt = expense.Date
            };
            data.Receipts.Add(receipt);
            expense.ReceiptId = receipt.Id;
            suppliers.Add(supplierId);
            attached++;
        }
    }

    /// <summary>Whether this is one of the receipts <see cref="Attach"/> made.</summary>
    public static bool IsSample(Receipt receipt) => receipt.FileName.StartsWith(FilePrefix, StringComparison.Ordinal);

    /// <summary>What the purchase's receipt prints, or null when its items and charges don't add up to its total, since a receipt that disagrees with its expense would look wrong.</summary>
    private static ReceiptImage.Content? ContentFor(CompanyData data, Expense expense, string shop, Models.Common.Address address, string time)
    {
        var items = expense.LineItems
            .Where(li => li.Quantity != 0 && li.UnitPrice != 0)
            .Select(li =>
            {
                var name = data.Products.FirstOrDefault(p => p.Id == li.ProductId)?.Name ?? li.Description;
                return (Name: li.Quantity == 1 ? name : $"{li.Quantity:0.##} x {name}", Price: Math.Round(li.Quantity * li.UnitPrice, 2));
            })
            .ToList();
        if (items.Count == 0 || string.IsNullOrWhiteSpace(address.Street))
            return null;

        var subtotal = items.Sum(i => i.Price);
        var amounts = new List<(string Label, decimal Amount)> { ("Subtotal", subtotal) };
        if (expense.Discount != 0) amounts.Add(("Discount", -expense.Discount));
        if (expense.ShippingCost != 0) amounts.Add(("Shipping", expense.ShippingCost));
        if (expense.Fee != 0) amounts.Add(("Fee", expense.Fee));
        if (expense.TaxAmount != 0)
        {
            var rate = expense.TaxAmount / subtotal * 100m;
            amounts.Add((Math.Abs(rate - Math.Round(rate)) < 0.05m ? $"Tax ({Math.Round(rate):0}%)" : "Tax", expense.TaxAmount));
        }

        if (Math.Abs(amounts.Skip(1).Sum(a => a.Amount) + subtotal - expense.Total) >= 0.01m)
            return null;

        var city = string.Join("  ", new[] { $"{address.City}, {address.State}".Trim(' ', ','), address.ZipCode }
            .Where(part => !string.IsNullOrWhiteSpace(part)));
        var footnote = string.IsNullOrWhiteSpace(expense.ReferenceNumber) ? null : $"Order {expense.ReferenceNumber}";

        return new ReceiptImage.Content(shop, address.Street, city, expense.Date, time, items, amounts, expense.Total, footnote);
    }
}
