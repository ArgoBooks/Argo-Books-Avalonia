using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services;

public class BankImportCreation
{
    public List<Transaction> CreatedTransactions { get; } = [];
    public List<OwnerMoneyEntry> CreatedOwnerMoney { get; } = [];
    public List<object> CreatedEntities { get; } = [];

    /// <summary>The "No tax" code made for a company whose home country has no rules.</summary>
    public List<TaxCode> TaxCodes { get; } = [];

    private readonly List<ReleasedLine> _releasedLines = [];

    public void Undo(CompanyData data)
    {
        ReleaseMatchedLines(data);

        foreach (var tx in CreatedTransactions)
        {
            if (tx is Expense e) data.Expenses.RemoveRecord(e);
            else if (tx is Revenue r) data.Revenues.RemoveRecord(r);
        }

        foreach (var entry in CreatedOwnerMoney)
            data.OwnerMoney.RemoveRecord(entry);

        foreach (var entity in CreatedEntities)
        {
            if (entity is Supplier s) data.Suppliers.RemoveRecord(s);
            else if (entity is Customer c) data.Customers.RemoveRecord(c);
            else if (entity is Product p) data.Products.RemoveRecord(p);
            else if (entity is Category cat) data.Categories.RemoveRecord(cat);
        }

        IntegrationTaxCodes.RemoveUnused(data, TaxCodes);

        // The rows are gone, so their queued conversions have nothing left to convert, and
        // nothing else prunes an entry whose row no longer exists.
        UsdConversion.Restore(data, CreatedTransactions.Select(UsdConversion.KeyOf), []);

        data.MarkAsModified();
    }

    public void Redo(CompanyData data)
    {
        foreach (var entity in CreatedEntities)
        {
            if (entity is Supplier s) data.Suppliers.RestoreRecord(s);
            else if (entity is Customer c) data.Customers.RestoreRecord(c);
            else if (entity is Product p) data.Products.RestoreRecord(p);
            else if (entity is Category cat) data.Categories.RestoreRecord(cat);
        }

        foreach (var code in TaxCodes)
            if (!data.TaxCodes.Contains(code)) data.TaxCodes.Add(code);

        foreach (var tx in CreatedTransactions)
        {
            if (tx is Expense e) data.Expenses.RestoreRecord(e);
            else if (tx is Revenue r) data.Revenues.RestoreRecord(r);
        }

        foreach (var entry in CreatedOwnerMoney)
            data.OwnerMoney.RestoreRecord(entry);

        // A row converted before the undo already has its USD figure, so only still-pending rows requeue.
        foreach (var tx in CreatedTransactions)
            UsdConversion.Requeue(data, tx);

        RelinkReleasedLines();
        data.MarkAsModified();
    }


    /// <summary>
    /// Frees statement lines matched to this import's rows, whether linked at import or matched
    /// afterwards, so undo doesn't leave them Matched to rows that no longer exist.
    /// </summary>
    private void ReleaseMatchedLines(CompanyData data)
    {
        _releasedLines.Clear();
        foreach (var line in data.BankImportSessions.SelectMany(s => s.Lines))
        {
            if (line.MatchStatus != BankLineMatchStatus.Matched || line.MatchedRecordType is not { } type)
                continue;

            IRecord? record = type == BookRecordType.OwnerMoney
                ? CreatedOwnerMoney.FirstOrDefault(o => o.Id == line.MatchedRecordId)
                : CreatedTransactions.FirstOrDefault(t =>
                    t.Id == line.MatchedRecordId && (t is Revenue ? BookRecordType.Revenue : BookRecordType.Expense) == type);
            if (record == null) continue;

            _releasedLines.Add(new ReleasedLine(line, record, type, line.MatchedDate, line.MatchConfidence));
            line.MatchStatus = BankLineMatchStatus.Unmatched;
            line.MatchedRecordType = null;
            line.MatchedRecordId = null;
            line.MatchedDate = null;
            line.MatchConfidence = 0;
        }
    }

    private void RelinkReleasedLines()
    {
        foreach (var released in _releasedLines)
        {
            // The line was matched or ignored some other way in between, so the row gives up its flag.
            if (released.Line.MatchStatus is BankLineMatchStatus.Matched or BankLineMatchStatus.Ignored)
            {
                switch (released.Record)
                {
                    case Transaction t:
                        t.BankMatched = false;
                        t.BankMatchedDate = null;
                        t.BankMatchedLineId = null;
                        break;
                    case OwnerMoneyEntry o:
                        o.BankMatched = false;
                        o.BankMatchedDate = null;
                        o.BankMatchedLineId = null;
                        break;
                }
                continue;
            }

            released.Line.MatchStatus = BankLineMatchStatus.Matched;
            released.Line.MatchedRecordType = released.Type;
            released.Line.MatchedRecordId = released.Record.Id;
            released.Line.MatchedDate = released.MatchedDate;
            released.Line.MatchConfidence = released.Confidence;
        }

        _releasedLines.Clear();
    }

    private sealed record ReleasedLine(
        BankStatementLine Line, IRecord Record, BookRecordType Type, DateTime? MatchedDate, double Confidence);
}

/// <summary>
/// Turns resolved unmatched bank lines into Expense/Revenue transactions or owner money entries,
/// auto-creating any new supplier/customer/category, and marks each line matched to its new record.
/// </summary>
/// <param name="rates">
/// The USD rate for a currency on a date. Injectable so tests needn't install the exchange rate
/// singleton; defaults to its cache-only exact-date rate.
/// </param>
/// <param name="rules">The sales tax rules the lines' codes come from; the app's own when null.</param>
public class BankLineImportService(UsdRateSource? rates = null, SalesTaxRulesService? rules = null)
{
    /// <summary>The code a line starts with in the review, from its supplier or customer, product and category; null for a company not registered for sales tax, which imports every line with no tax.</summary>
    public static string? StartingTaxCode(ImportTaxContext tax, BankLineResolution line)
    {
        if (line.Type == BookRecordType.OwnerMoney || SalesTaxRegistrations.Of(tax.Data).Count == 0)
            return null;

        var date = line.Line.Date.Date;
        var product = line.ProductId is { } productId ? tax.Data.GetProduct(productId) : null;
        var isService = product?.ItemType == "Service";
        return line.Type == BookRecordType.Revenue
            ? tax.Chooser.ForSale(new SaleContext(date, line.CounterpartyId, product?.Id, isService, Math.Abs(line.Line.Amount))).CodeId
            : tax.Chooser.ForPurchase(new PurchaseContext(date, line.CounterpartyId, product?.Id, line.ProductCategoryId ?? product?.CategoryId, isService)).CodeId;
    }

    public BankImportCreation CreateFromLines(CompanyData data, IReadOnlyList<BankLineResolution> resolutions, bool linkToBankLine = true, string? importSource = null)
    {
        var creation = new BankImportCreation();

        // A statement file carries no currency, so its amounts are in the company's currency; a connected account's lines name theirs.
        var companyCurrency = string.IsNullOrWhiteSpace(data.Settings.Localization.Currency)
            ? "USD"
            : data.Settings.Localization.Currency;

        // Dedup caches so repeated rows reuse one created entity instead of making duplicates.
        var supplierCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var customerCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var categoryCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var productCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var expenseIds = IdGenerator.TakenSet(data.Expenses.Select(e => e.Id));
        var revenueIds = IdGenerator.TakenSet(data.Revenues.Select(r => r.Id));
        var ownerMoneyIds = IdGenerator.TakenSet(data.OwnerMoney.Select(o => o.Id));
        var isIndian = India.IndiaCompany.Is(data);
        var tax = new ImportTaxContext(data, rules, creation.TaxCodes);
        var registered = SalesTaxRegistrations.Of(data).Count > 0;

        foreach (var r in resolutions)
        {
            if (r.Type == BookRecordType.OwnerMoney)
            {
                // An owner entry's amount is above zero, so a zero line has nothing to record.
                if (r.Line.Amount == 0) continue;

                var entry = new OwnerMoneyEntry
                {
                    Id = new IdGenerator(data).NextOwnerMoneyId(ownerMoneyIds),
                    Date = r.Line.Date.Date,
                    Direction = r.Line.Amount > 0 ? OwnerMoneyDirection.In : OwnerMoneyDirection.Out,
                    Amount = Math.Abs(r.Line.Amount),
                    Currency = r.Line.Currency ?? companyCurrency,
                    Description = r.Line.Description.Trim(),
                    ImportSource = importSource ?? "Bank statement",
                    CreatedAt = DateTime.UtcNow
                };

                if (linkToBankLine)
                {
                    entry.BankMatched = true;
                    entry.BankMatchedLineId = r.Line.Id;
                    entry.BankMatchedDate = DateTime.UtcNow;
                }

                data.OwnerMoney.Add(entry);

                if (linkToBankLine)
                    MarkLineMatched(r.Line, BookRecordType.OwnerMoney, entry.Id);

                creation.CreatedOwnerMoney.Add(entry);
                continue;
            }

            var isExpense = r.Type == BookRecordType.Expense;

            // Resolve / create counterparty.
            string? counterpartyId = r.CounterpartyId;
            if (counterpartyId == null && !string.IsNullOrWhiteSpace(r.NewCounterpartyName))
            {
                counterpartyId = isExpense
                    ? ResolveSupplier(data, creation, supplierCache, r.NewCounterpartyName!)
                    : ResolveCustomer(data, creation, customerCache, r.NewCounterpartyName!);
            }

            // Resolve / create the product that carries the category for this transaction.
            string? productId = r.ProductId;
            if (productId == null && !string.IsNullOrWhiteSpace(r.NewProductName))
            {
                var type = isExpense ? CategoryType.Expense : CategoryType.Revenue;
                var categoryId = r.ProductCategoryId;
                // A category id that resolves to nothing, deleted or invented by the model, is dropped rather than carried through.
                if (!string.IsNullOrEmpty(categoryId) && data.GetCategory(categoryId) == null)
                    categoryId = null;
                if (categoryId == null && !string.IsNullOrWhiteSpace(r.NewProductCategoryName))
                    categoryId = ResolveCategory(data, creation, categoryCache, r.NewProductCategoryName!, type);

                productId = ResolveProduct(data, creation, productCache, r.NewProductName!, categoryId, type);
            }

            var draft = new TransactionDraft(
                Date: r.Line.Date,
                Description: r.Line.Description,
                Total: Math.Abs(r.Line.Amount),
                CounterpartyId: counterpartyId,
                Notes: ImportTracking.BankNote,
                OriginalCurrency: r.Line.Currency ?? companyCurrency,
                ProductId: productId);

            Transaction tx = isExpense
                ? TransactionFactory.CreateExpense(data, draft, expenseIds)
                : TransactionFactory.CreateRevenue(data, draft, revenueIds);

            // A statement gives only the money that moved, which holds any tax, so the tax is worked out from inside it whatever the country's prices usually do.
            var codeId = registered ? r.TaxCodeId : IntegrationTaxCodes.HomeNoTax(data, tax.Catalog, tax.Rules, tx.Date, tax.NewCodes);
            var taxGiven = r.TaxAmount is { } given && given >= 0 && given < tx.Total;
            if (taxGiven)
            {
                tx.TaxAmount = r.TaxAmount!.Value;
                tx.TaxRate = Math.Round(tx.TaxAmount / (tx.Total - tx.TaxAmount) * 100m, 3, MidpointRounding.AwayFromZero);
            }
            ImportedTax.Apply(tax, tx, codeId, pricesIncludeTax: true, taxGiven: taxGiven);

            UsdConversion.Apply(data, tx, UsdConversion.CachedRate(tx.OriginalCurrency, tx.Date, rates));
            tx.ImportSource = importSource;
            if (isIndian && India.UpiReferences.OfUpiTransfer(r.Line.Description) is { } utr)
            {
                tx.PaymentMethod = PaymentMethod.Upi;
                tx.ReferenceNumber = utr;
            }

            if (linkToBankLine)
            {
                tx.BankMatched = true;
                tx.BankMatchedLineId = r.Line.Id;
                tx.BankMatchedDate = DateTime.UtcNow;
            }

            if (isExpense) data.Expenses.Add((Expense)tx);
            else data.Revenues.Add((Revenue)tx);

            if (linkToBankLine)
                MarkLineMatched(r.Line, r.Type, tx.Id);

            creation.CreatedTransactions.Add(tx);
        }

        data.MarkAsModified();
        return creation;
    }

    private static void MarkLineMatched(BankStatementLine line, BookRecordType type, string recordId)
    {
        line.MatchStatus = BankLineMatchStatus.Matched;
        line.MatchedRecordType = type;
        line.MatchedRecordId = recordId;
        line.MatchedDate = DateTime.UtcNow;
    }


    private static string ResolveSupplier(CompanyData data, BankImportCreation creation,
        Dictionary<string, string> cache, string name)
    {
        var key = name.Trim();
        if (cache.TryGetValue(key, out var cached)) return cached;

        var existing = ImportLookup.FindSupplier(data, null, key);
        if (existing != null) { cache[key] = existing.Id; return existing.Id; }

        var supplier = new Supplier { Id = new IdGenerator(data).NextSupplierId(), Name = key };
        data.Suppliers.Add(supplier);
        creation.CreatedEntities.Add(supplier);
        cache[key] = supplier.Id;
        return supplier.Id;
    }

    private static string ResolveCustomer(CompanyData data, BankImportCreation creation,
        Dictionary<string, string> cache, string name)
    {
        var key = name.Trim();
        if (cache.TryGetValue(key, out var cached)) return cached;

        var existing = ImportLookup.FindCustomer(data, null, key);
        if (existing != null) { cache[key] = existing.Id; return existing.Id; }

        var customer = new Customer { Id = new IdGenerator(data).NextCustomerId(), Name = key };
        data.Customers.Add(customer);
        creation.CreatedEntities.Add(customer);
        cache[key] = customer.Id;
        return customer.Id;
    }

    private static string ResolveCategory(CompanyData data, BankImportCreation creation,
        Dictionary<string, string> cache, string name, CategoryType type)
    {
        var key = $"{type}|{name.Trim()}";
        if (cache.TryGetValue(key, out var cached)) return cached;

        var category = ImportLookup.FindOrCreateCategory(data, type, name.Trim(), out var created);
        if (created) creation.CreatedEntities.Add(category);
        cache[key] = category.Id;
        return category.Id;
    }

    private static string ResolveProduct(CompanyData data, BankImportCreation creation,
        Dictionary<string, string> cache, string name, string? categoryId, CategoryType type)
    {
        var key = $"{type}|{name.Trim()}";
        if (cache.TryGetValue(key, out var cached)) return cached;

        var existing = ImportLookup.FindProduct(data, name.Trim(), type);
        if (existing != null) { cache[key] = existing.Id; return existing.Id; }

        var product = new Product
        {
            Id = new IdGenerator(data).NextProductId(),
            Name = name.Trim(),
            CategoryId = categoryId,
            Type = type,
            ItemType = "Product"
        };
        data.Products.Add(product);
        creation.CreatedEntities.Add(product);
        cache[key] = product.Id;
        return product.Id;
    }
}
