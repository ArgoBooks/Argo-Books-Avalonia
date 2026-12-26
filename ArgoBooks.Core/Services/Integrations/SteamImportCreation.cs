using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>Everything one Steam import made and every earlier Steam record it replaced, so the import undoes and redoes as one step.</summary>
public class SteamImportCreation : IntegrationImportCreation
{
    /// <summary>The "No tax" code made for a company whose home country has no rules.</summary>
    public List<TaxCode> TaxCodes { get; } = [];

    public List<Revenue> ReplacedRevenues { get; } = [];
    public List<Expense> ReplacedExpenses { get; } = [];
    public List<Return> ReplacedReturns { get; } = [];

    public string? PreviousHighwatermark { get; set; }
    public string? NewHighwatermark { get; set; }

    /// <summary>How many imported days already had Steam records in the books.</summary>
    public int UpdatedDays { get; set; }

    private readonly Dictionary<Return, ReturnRefunds.Refund> _replacedRefunds = [];

    public override bool AnyCreated =>
        base.AnyCreated || TaxCodes.Count > 0
        || ReplacedRevenues.Count > 0 || ReplacedExpenses.Count > 0 || ReplacedReturns.Count > 0;

    /// <summary>Takes a day's earlier Steam records out of the books and keeps them for undo.</summary>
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

        var steam = data.Settings.Integrations.Steam;
        steam.Highwatermark = PreviousHighwatermark;
        steam.LastSyncTime = PreviousSyncTime;
    }

    protected override void BeforeRedo(CompanyData data) =>
        Remove(data, ReplacedRevenues, ReplacedExpenses, ReplacedReturns);

    protected override void RedoIntegrationState(CompanyData data)
    {
        foreach (var code in TaxCodes) if (!data.TaxCodes.Contains(code)) data.TaxCodes.Add(code);

        var steam = data.Settings.Integrations.Steam;
        steam.Highwatermark = NewHighwatermark;
        steam.LastSyncTime = NewSyncTime;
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
