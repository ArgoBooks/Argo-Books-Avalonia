using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services;

/// <summary>Marks some or all of a sale or purchase lost or damaged, one record per line (docs/Calculations.md §10, Returns and Losses).</summary>
public static class TransactionLosses
{
    /// <summary>Records a loss for each line given a quantity, never more than is left of it, and gives back the records made.</summary>
    public static List<LostDamaged> Record(CompanyData data, Transaction transaction, IReadOnlyDictionary<int, decimal> quantities,
        LostDamagedReason reason, string notes, DateTime dateDiscovered)
    {
        var lines = TransactionReturns.LinesOf(data, transaction);
        var ids = new IdGenerator(data);
        var records = new List<LostDamaged>();
        foreach (var (index, wanted) in quantities.OrderBy(kv => kv.Key))
        {
            if (index < 0 || index >= lines.Count)
                continue;
            var line = lines[index];
            var quantity = Math.Min(wanted, line.Left);
            if (quantity <= 0)
                continue;

            var record = new LostDamaged
            {
                Id = ids.NextLostDamagedId(),
                ProductId = line.Item.ProductId ?? "",
                InventoryItemId = transaction.Id,
                LineIndex = index,
                Quantity = quantity,
                Reason = reason,
                DateDiscovered = dateDiscovered,
                ValueLost = ReturnLossAmounts.LostValue(transaction, index, quantity),
                Notes = notes,
                CreatedAt = DateTime.UtcNow
            };
            data.LostDamaged.Add(record);
            records.Add(record);
        }
        return records;
    }
}
