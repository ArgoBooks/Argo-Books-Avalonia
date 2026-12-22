namespace ArgoBooks.Core.Services;

/// <summary>What the Income Statement adds up for a date range, in one currency. Amounts are zero when <see cref="NeedsRates"/> is true, and a sale, expense or refund still waiting for its rate makes <see cref="ConversionsPending"/> true.</summary>
/// <param name="SalesTaxKept">Sales tax a simplified scheme lets the business keep, which is income and is not in <see cref="Sales"/>.</param>
/// <param name="SalesTaxKeptCredit">The part of <see cref="SalesTaxKept"/> the scheme's credits make up, such as the Quick Method's 1% credit.</param>
public sealed record IncomeStatementFigures(
    string Currency, bool NeedsRates, decimal Sales, decimal Refunds, decimal CostOfGoods, bool CostPending,
    IReadOnlyDictionary<string, decimal> ExpenseByCategoryId, decimal Wages, decimal EmployerContributions, bool PayrollPending,
    decimal BadDebts, bool BadDebtsPending, decimal Depreciation, decimal GainOnDisposal, bool AssetsPending, decimal NetIncome,
    bool ConversionsPending, decimal SalesTaxKept = 0m, decimal SalesTaxKeptCredit = 0m);
