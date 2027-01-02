using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>What the Square settings hold about past syncs, kept before and after an import so undo and redo put it back.</summary>
public sealed record SquareSyncState(
    DateTime? LastSyncTime,
    string? SalesCategoryId,
    string? TipsCategoryId,
    string? FeesCategoryId,
    IReadOnlyList<SquarePayoutRecord> ImportedPayouts,
    IReadOnlyList<SquareImportedDay> ImportedDays)
{
    public static SquareSyncState Of(SquareIntegrationSettings square) => new(
        square.LastSyncTime, square.SalesCategoryId, square.TipsCategoryId, square.FeesCategoryId,
        [.. square.ImportedPayouts], [.. square.ImportedDays]);

    public void ApplyTo(SquareIntegrationSettings square)
    {
        square.LastSyncTime = LastSyncTime;
        square.SalesCategoryId = SalesCategoryId;
        square.TipsCategoryId = TipsCategoryId;
        square.FeesCategoryId = FeesCategoryId;
        square.ImportedPayouts = [.. ImportedPayouts];
        square.ImportedDays = [.. ImportedDays];
    }
}

/// <summary>Everything one Square import made and every earlier Square record it replaced, so the import undoes and redoes as one step.</summary>
public class SquareImportCreation : IntegrationImportCreation
{
    /// <summary>The "No tax" code made for a company whose home country has no rules.</summary>
    public List<TaxCode> TaxCodes { get; } = [];

    public List<Revenue> ReplacedRevenues { get; } = [];
    public List<Expense> ReplacedExpenses { get; } = [];
    public List<Return> ReplacedReturns { get; } = [];

    /// <summary>The payouts stored so Bank Matching sets their deposits aside.</summary>
    public List<SquarePayoutRecord> Payouts { get; } = [];

    /// <summary>How many imported days already had Square records in the books.</summary>
    public int UpdatedDays { get; set; }

    public SquareSyncState? Before { get; set; }
    public SquareSyncState? After { get; set; }

    private readonly Dictionary<Return, ReturnRefunds.Refund> _replacedRefunds = [];

    /// <summary>The stock the replaced sales gave back, so undo takes it out again.</summary>
    private readonly List<StockChange> _replacedStock = [];

    public override bool AnyCreated =>
        base.AnyCreated || TaxCodes.Count > 0 || Payouts.Count > 0
        || ReplacedRevenues.Count > 0 || ReplacedExpenses.Count > 0 || ReplacedReturns.Count > 0;

    /// <summary>Takes a day's earlier Square records out of the books and keeps them for undo.</summary>
    internal void Replace(CompanyData data, List<Revenue> revenues, List<Expense> expenses, List<Return> returns)
    {
        ReplacedRevenues.AddRange(revenues);
        ReplacedExpenses.AddRange(expenses);
        ReplacedReturns.AddRange(returns);
        Remove(data, revenues, expenses, returns);
    }

    protected override void UndoIntegrationState(CompanyData data)
    {
        foreach (var code in TaxCodes) data.TaxCodes.Remove(code);

        InventoryStockService.Revert(data, _replacedStock);
        _replacedStock.Clear();
        foreach (var revenue in ReplacedRevenues)
        {
            data.Revenues.RestoreRecord(revenue);
            UsdConversion.Requeue(data, revenue);
        }
        foreach (var expense in ReplacedExpenses)
        {
            data.Expenses.RestoreRecord(expense);
            UsdConversion.Requeue(data, expense);
        }
        foreach (var ret in ReplacedReturns)
        {
            data.Returns.RestoreRecord(ret);
            if (_replacedRefunds.TryGetValue(ret, out var refund))
                ReturnRefunds.Restore(data, ret, refund);
        }

        Before?.ApplyTo(data.Settings.Integrations.Square);
    }

    protected override void BeforeRedo(CompanyData data)
    {
        _replacedStock.Clear();
        Remove(data, ReplacedRevenues, ReplacedExpenses, ReplacedReturns);
    }

    protected override void RedoIntegrationState(CompanyData data)
    {
        foreach (var code in TaxCodes) if (!data.TaxCodes.Contains(code)) data.TaxCodes.Add(code);

        After?.ApplyTo(data.Settings.Integrations.Square);
    }

    private void Remove(CompanyData data, List<Revenue> revenues, List<Expense> expenses, List<Return> returns)
    {
        foreach (var ret in returns)
        {
            if (ReturnRefunds.Find(data, ret) is { } refund)
            {
                _replacedRefunds[ret] = refund;
                ReturnRefunds.Remove(data, refund);
            }
            data.Returns.RemoveRecord(ret);
        }

        // A record taken out has nothing left for its queued conversion to convert.
        foreach (var revenue in revenues)
        {
            // A new sale that reuses the id would give this stock back too, but a day left with no sale has nothing else to do it.
            _replacedStock.AddRange(InventoryStockService.ApplyEdit(data, revenue.LineItems, [], revenue, isPurchase: false, "Revenue deleted"));
            data.Revenues.RemoveRecord(revenue);
            UsdConversion.Set(data, UsdConversion.KeyOf(revenue), null);
        }
        foreach (var expense in expenses)
        {
            data.Expenses.RemoveRecord(expense);
            UsdConversion.Set(data, UsdConversion.KeyOf(expense), null);
        }
    }
}
