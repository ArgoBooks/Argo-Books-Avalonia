namespace ArgoBooks.Core.Services;

/// <summary>What the Balance Sheet lists on one day, in one currency. Pending is true when a rate a figure needs is missing, and that part is left out.</summary>
/// <param name="TaxOwed">Sales tax owed, with what pay runs withheld and the employer added that hasn't been paid over yet.</param>
/// <param name="OtherOwed">Bills and purchase orders owed, with the security deposits still held.</param>
public sealed record BalanceSheetFigures(
    decimal Cash, decimal AccountsReceivable, decimal Inventory, decimal NetFixedAssets,
    decimal TaxOwed, decimal OtherOwed, decimal Loans, bool Pending)
{
    public decimal NetAssets => Cash + AccountsReceivable + Inventory + NetFixedAssets - TaxOwed - OtherOwed - Loans;
}
