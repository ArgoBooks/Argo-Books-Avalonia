namespace ArgoBooks.Core.Services;

/// <summary>What the Income Statement adds up for a date range, in one currency. Amounts are zero when <see cref="NeedsRates"/> is true, and a sale, expense or refund still waiting for its rate makes <see cref="ConversionsPending"/> true.</summary>
public sealed record IncomeStatementFigures(
    string Currency, bool NeedsRates, decimal Sales, decimal Refunds, decimal CostOfGoods, bool CostPending,
    IReadOnlyDictionary<string, decimal> ExpenseByCategoryId, decimal Wages, decimal EmployerContributions, bool PayrollPending,
    decimal BadDebts, bool BadDebtsPending, decimal Depreciation, decimal GainOnDisposal, bool AssetsPending, decimal NetIncome,
    bool ConversionsPending);
