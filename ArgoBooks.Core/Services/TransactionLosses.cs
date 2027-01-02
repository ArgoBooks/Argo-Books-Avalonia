using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services;

/// <summary>
/// Marks some or all of a sale or purchase lost or damaged, one record per line, with the purchase tax the law takes back
/// on bought goods and the stock they leave (docs/Calculations.md §10, Returns and Losses).
/// </summary>
public static class TransactionLosses
{
    /// <summary>Losses taken out of or put back into the books together, with the stock they moved, so undo and redo can swap them.</summary>
    public sealed class Change(IReadOnlyList<LostDamaged> records)
    {
        public IReadOnlyList<LostDamaged> Records { get; } = records;

        // Found by the adjustments under each loss's id every time, so a loss marked in an earlier session comes out the same way.
        private readonly List<(InventoryItem, StockAdjustment)> _removedStock = [];

        /// <summary>Takes the losses and the stock they moved out of the books.</summary>
        public void TakeOut(CompanyData data)
        {
            _removedStock.Clear();
            foreach (var record in Records)
            {
                data.LostDamaged.RemoveRecord(record);
                _removedStock.AddRange(InventoryStockService.RemoveMoves(data, record.Id));
            }
        }

        /// <summary>Puts the losses and the stock they moved back.</summary>
        public void PutBack(CompanyData data)
        {
            foreach (var record in Records)
                data.LostDamaged.RestoreRecord(record);
            InventoryStockService.RestoreMoves(data, _removedStock);
            _removedStock.Clear();
        }
    }

    /// <summary>
    /// Records a loss for each line given a quantity, never more than is left of it, and gives back the records made. Bought goods
    /// also leave stock, and take back the purchase tax claimed on them where the tax agency's rules ask for it for this reason.
    /// </summary>
    public static List<LostDamaged> Record(CompanyData data, Transaction transaction, IReadOnlyDictionary<int, decimal> quantities,
        LostDamagedReason reason, string notes, DateTime dateDiscovered, SalesTaxRulesService? rules = null)
    {
        var lines = TransactionReturns.LinesOf(data, transaction);
        // A purchase that never put its goods in stock, such as an imported one, has none to take out.
        var movesStock = transaction is Expense && !InventoryStockService.MovedNoStock(data, transaction, transaction.LineItems);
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
                ReversedTax = transaction is Expense purchase ? ReversedTax(purchase, index, quantity, reason, dateDiscovered, rules) : null,
                Notes = notes,
                CreatedAt = DateTime.UtcNow
            };
            data.LostDamaged.Add(record);
            records.Add(record);

            if (movesStock && InventoryStockService.TracksStock(data, line.Item))
                InventoryStockService.ApplyLoss(data, [(line.Item, quantity)], record.Id);
        }
        return records;
    }

    /// <summary>Takes losses recorded earlier out of the books with the stock they moved, and gives back what changed for redo.</summary>
    public static Change Remove(CompanyData data, IReadOnlyList<LostDamaged> records)
    {
        var change = new Change(records);
        change.TakeOut(data);
        return change;
    }

    /// <summary>
    /// The lost share of each purchase tax part whose agency takes the claim back for <paramref name="reason"/> on the day the loss
    /// was found: the line's share of the purchase's tax, split over its parts as a supplier credit splits it, or null when none does.
    /// </summary>
    private static List<RecordedTaxPart>? ReversedTax(Expense purchase, int lineIndex, decimal quantity, LostDamagedReason reason,
        DateTime discovered, SalesTaxRulesService? rules)
    {
        rules ??= SalesTaxRulesService.Shared;
        bool Reverses(RecordedTaxPart part) =>
            SalesTaxRegistrations.CountryOf(part.AgencyId) is { } country
            && rules.For(country)?.Agency(part.AgencyId)?.LossReversal is { } rule
            && rule.Applies(reason, discovered);
        if (!purchase.TaxParts.Any(Reverses))
            return null;

        var lost = new Dictionary<int, decimal> { [lineIndex] = quantity };
        var tax = TransactionReturns.AmountsFor(purchase, lost, false, false).Tax;
        var purchaseBeforeTax = purchase.Total - purchase.TaxAmount;
        var share = purchaseBeforeTax == 0 ? 0m : ReturnLossAmounts.LostValue(purchase, lineIndex, quantity) / purchaseBeforeTax;
        var charged = TaxPartMath.KeepFraction(TaxPartMath.ScaleTo(purchase.TaxParts.Where(p => !p.ReverseCharge).ToList(), tax), tax);
        var next = 0;
        var parts = purchase.TaxParts.Select(p =>
        {
            var part = p.ReverseCharge ? p.Clone() : charged[next++];
            if (p.ReverseCharge)
                part.Amount = TaxPartMath.Round(p.Amount * share);
            part.Taxable = TaxPartMath.Round(p.Taxable * share);
            return part;
        }).ToList();
        return parts.Where(p => Reverses(p) && p.Amount != 0).ToList() is { Count: > 0 } reversed ? reversed : null;
    }
}
