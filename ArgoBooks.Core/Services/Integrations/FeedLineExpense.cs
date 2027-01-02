using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>What an expense recorded from a Qonto or Wise line in Bank Matching starts with: the bank as the supplier of its own fees, the fees category, and Qonto's VAT.</summary>
public static class FeedLineExpense
{
    /// <summary>Whether Bank Matching offers to record the line as an expense: money out of a connected account or a Wise statement, not matched or set aside yet.</summary>
    public static bool CanRecord(string? feedAccountId, BankStatementLine line) =>
        feedAccountId != null && line.Amount < 0 && line.MatchStatus is BankLineMatchStatus.Unmatched or BankLineMatchStatus.Suggested;

    /// <summary>The bank a line's account belongs to, as its own name: Qonto or Wise.</summary>
    public static string BankOf(string feedAccountId) =>
        feedAccountId.StartsWith(QontoFeedSync.FeedPrefix, StringComparison.Ordinal) ? "Qonto" : "Wise";

    /// <summary>The line as an expense to create. <paramref name="feeProductName"/> names the item a fee line is recorded under, such as "Qonto fees".</summary>
    public static BankLineResolution Resolution(CompanyData data, BankStatementLine line, string feedAccountId, string feeProductName,
        SalesTaxRulesService? rules = null)
    {
        var isQonto = BankOf(feedAccountId) == "Qonto";
        var feed = isQonto ? data.Settings.Integrations.Qonto : data.Settings.Integrations.Wise;
        var resolution = new BankLineResolution { Line = line, Type = BookRecordType.Expense };

        var supplierName = (line.IsFeeLine ? BankOf(feedAccountId) : line.CounterpartyName ?? line.Description).Trim();
        if (supplierName.Length > 0)
        {
            if (ImportLookup.FindSupplier(data, null, supplierName) is { } supplier)
                resolution.CounterpartyId = supplier.Id;
            else
                resolution.NewCounterpartyName = supplierName;
        }

        if (line.IsFeeLine && feed.FeesCategoryId is { } categoryId && data.GetCategory(categoryId) is { Type: CategoryType.Expense })
        {
            resolution.NewProductName = feeProductName;
            resolution.ProductCategoryId = categoryId;
        }

        // Only a business registered for VAT claims it back, so one that is not keeps the whole amount as the cost.
        if (isQonto && feed.UseBankVat && line.VatAmount is { } vat && SalesTaxRegistrations.Of(data).Count > 0 && vat < Math.Abs(line.Amount))
        {
            resolution.TaxAmount = vat;
            if (vat != 0 && line.VatRate is { } rate)
                resolution.TaxCodeId = CodeAtRate(data, line.Date, rate, resolution.CounterpartyId, resolution.ProductCategoryId, rules);
        }
        return resolution;
    }

    /// <summary>The purchase code charging the rate: the one the supplier and category would start with when it does, otherwise the first standard or reduced code at that rate.</summary>
    internal static string? CodeAtRate(CompanyData data, DateTime date, decimal rate, string? supplierId, string? categoryId, SalesTaxRulesService? rules)
    {
        var tax = new ImportTaxContext(data, rules);
        var atRate = tax.Catalog.ForPurchases(date)
            .Where(c => c.Treatment != TaxTreatment.ReverseCharge && c.Parts.Count > 0 && Math.Abs(c.Percent - rate) < 0.01m)
            .ToList();
        var chosen = tax.Chooser.ForPurchase(new PurchaseContext(date, supplierId, null, categoryId, false)).CodeId;
        return (atRate.FirstOrDefault(c => c.Id == chosen)
                ?? atRate.FirstOrDefault(c => c.Treatment == TaxTreatment.Standard)
                ?? atRate.FirstOrDefault())?.Id;
    }
}
