using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.AI;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.BooksImport;

/// <summary>How one of the program's tax rates is brought in: the Argo Books code it matches, or null when its tax comes from the amounts.</summary>
public sealed record BooksTaxMatch(string SourceCode, string? CodeId, int Lines);

/// <summary>What a move from Xero or MYOB will bring in, shown before anything is written.</summary>
public sealed class BooksImportSummary
{
    public BooksSource Source { get; init; }
    public int NewCustomers { get; set; }
    public int MatchedCustomers { get; set; }
    public int NewSuppliers { get; set; }
    public int MatchedSuppliers { get; set; }
    public int NewProducts { get; set; }
    public int MatchedProducts { get; set; }
    public int NewCategories { get; set; }
    public int Invoices { get; set; }
    public int UnpaidInvoices { get; set; }
    public decimal InvoicesTotal { get; set; }
    public int Bills { get; set; }
    public int UnpaidBills { get; set; }
    public decimal BillsTotal { get; set; }
    public int MoneyIn { get; set; }
    public decimal MoneyInTotal { get; set; }
    public int MoneyOut { get; set; }
    public decimal MoneyOutTotal { get; set; }
    public int OwnerEntries { get; set; }

    /// <summary>The one currency every amount is in, or null when they are in more than one.</summary>
    public string? Currency { get; set; }

    public BooksOpeningBalance? OpeningBalance { get; set; }

    /// <summary>True when the company already has an opening balance, which the import leaves as it is.</summary>
    public bool OpeningBalanceKept { get; set; }

    public List<BooksTaxMatch> TaxMatches { get; } = [];
    public List<BooksNote> Notes { get; } = [];

    public bool HasAnything =>
        NewCustomers + MatchedCustomers + NewSuppliers + MatchedSuppliers + NewProducts + MatchedProducts + NewCategories
        + Invoices + Bills + MoneyIn + MoneyOut + OwnerEntries > 0 || (OpeningBalance != null && !OpeningBalanceKept);
}

/// <summary>The rows a move brings in, in the order they go in, with ids already given to each new person and product.</summary>
public sealed class BooksImportPlan
{
    public required BooksExport Export { get; init; }
    public List<LlmProcessedData> Chunks { get; } = [];
    internal List<(string Name, CategoryType Type)> Categories { get; } = [];
}

/// <summary>What a finished move brought in.</summary>
public sealed class BooksImportOutcome
{
    public List<SheetImportResult> Results { get; } = [];
    public bool OpeningBalanceSet { get; set; }
}

/// <summary>Brings books read from Xero or MYOB into a company through the same import the spreadsheet and AI imports use, so people are matched by name and tax codes, currencies and filed periods are handled the same way.</summary>
public static class BooksImporter
{
    public const string XeroSource = "xero";
    public const string MyobSource = "myob";

    /// <summary>The options a move imports with: nothing already in the company is changed, and nothing dated in a filed return is added.</summary>
    public static ImportOptions Options(BooksSource source) => new()
    {
        SkipExistingRecords = true,
        SkipFiledPeriods = true,
        AutoCreateMissingReferences = true,
        ImportSource = source == BooksSource.Xero ? XeroSource : MyobSource
    };

    /// <summary>What the move will bring in, worked out without changing the company.</summary>
    public static BooksImportSummary Summarize(CompanyData data, BooksExport export)
    {
        var resolved = Resolve(data, export);
        var summary = new BooksImportSummary
        {
            Source = export.Source,
            NewCustomers = resolved.Customers.Values.Count(id => id == null),
            MatchedCustomers = resolved.Customers.Values.Count(id => id != null),
            NewSuppliers = resolved.Suppliers.Values.Count(id => id == null),
            MatchedSuppliers = resolved.Suppliers.Values.Count(id => id != null),
            NewProducts = resolved.Products.Values.Count(p => p.ExistingId == null),
            MatchedProducts = resolved.Products.Values.Count(p => p.ExistingId != null),
            NewCategories = resolved.NewCategories.Count,
            OpeningBalance = export.OpeningBalance,
            OpeningBalanceKept = export.OpeningBalance != null && data.Settings.OpeningBalance != null
        };

        foreach (var document in resolved.Documents)
        {
            var total = Totals(document.Lines, document.PricesIncludeTax, document.Freight, document.Tax).Total;
            var paid = IsPaid(document, total);
            if (document.IsSale)
            {
                summary.Invoices++;
                summary.InvoicesTotal += total;
                if (!paid)
                    summary.UnpaidInvoices++;
            }
            else
            {
                summary.Bills++;
                summary.BillsTotal += total;
                if (!paid)
                    summary.UnpaidBills++;
            }
        }

        foreach (var split in resolved.Money)
        {
            if (split.Trading.Count > 0)
            {
                var total = Totals(split.Trading, false, 0m, split.Trading.Sum(l => l.Tax)).Total;
                if (split.Entry.MoneyIn)
                {
                    summary.MoneyIn++;
                    summary.MoneyInTotal += total;
                }
                else
                {
                    summary.MoneyOut++;
                    summary.MoneyOutTotal += total;
                }
            }
            summary.OwnerEntries += split.Owner.Count > 0 ? 1 : 0;
        }

        var currencies = resolved.Documents.Select(d => d.Currency).Concat(resolved.Money.Select(m => m.Entry.Currency))
            .Select(c => string.IsNullOrWhiteSpace(c) ? CompanyCurrency(data) : c.Trim().ToUpperInvariant()).Distinct().ToList();
        summary.Currency = currencies.Count <= 1 ? currencies.FirstOrDefault() ?? CompanyCurrency(data) : null;

        foreach (var group in resolved.TaxedLines.Where(l => !string.IsNullOrWhiteSpace(l.TaxCode)).GroupBy(l => l.TaxCode!.Trim(), StringComparer.OrdinalIgnoreCase))
            summary.TaxMatches.Add(new BooksTaxMatch(group.Key, resolved.CodeOf(group.Key), group.Count()));

        summary.Notes.AddRange(export.Notes);
        if (resolved.OtherMovements > 0)
            summary.Notes.Add(new BooksNote(BooksNoteKind.OtherAccountMovements, resolved.OtherMovements));
        var partlyPaidBills = resolved.Documents.Count(d => !d.IsSale && d.AmountPaid > 0 && !IsPaid(d, Totals(d.Lines, d.PricesIncludeTax, d.Freight, d.Tax).Total));
        if (partlyPaidBills > 0)
            summary.Notes.Add(new BooksNote(BooksNoteKind.PartlyPaidBills, partlyPaidBills));
        return summary;
    }

    /// <summary>The dates the move's amounts are converted at, so their exchange rates can be fetched first.</summary>
    public static List<DateTime> TransactionDates(CompanyData data, BooksExport export)
    {
        var resolved = Resolve(data, export);
        var dates = resolved.Documents.Select(d => d.Date).Concat(resolved.Money.Select(m => m.Entry.Date)).ToList();
        if (export.OpeningBalance is { } opening && data.Settings.OpeningBalance == null)
            dates.Add(opening.Date);
        return dates.Select(d => d.Date).Distinct().ToList();
    }

    /// <summary>The rows to import. New customers, suppliers and products are given their ids here, so it runs after the company's state is saved for undo.</summary>
    public static BooksImportPlan Plan(CompanyData data, BooksExport export)
    {
        var resolved = Resolve(data, export);
        var plan = new BooksImportPlan { Export = export };
        plan.Categories.AddRange(resolved.NewCategories);
        var ids = new IdGenerator(data);

        var customerIds = new Dictionary<string, string>(StringComparer.Ordinal);
        var supplierIds = new Dictionary<string, string>(StringComparer.Ordinal);
        var customers = new List<JsonElement>();
        var suppliers = new List<JsonElement>();
        foreach (var contact in export.Contacts)
        {
            var key = BooksReading.NameKey(contact.Name);
            if (resolved.Customers.TryGetValue(key, out var existingCustomer))
            {
                customerIds[key] = existingCustomer ?? ids.NextCustomerId();
                if (existingCustomer == null)
                    customers.Add(CustomerRow(customerIds[key], contact));
            }
            if (resolved.Suppliers.TryGetValue(key, out var existingSupplier))
            {
                supplierIds[key] = existingSupplier ?? ids.NextSupplierId();
                if (existingSupplier == null)
                    suppliers.Add(SupplierRow(supplierIds[key], contact));
            }
        }

        var productIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var products = new List<JsonElement>();
        foreach (var (key, product) in resolved.Products)
        {
            productIds[key] = product.ExistingId ?? ids.NextProductId();
            if (product.ExistingId == null)
                products.Add(ProductRow(productIds[key], product));
        }

        string? ProductOf(BooksLine line, bool sale)
        {
            if (line.ItemCode != null && productIds.TryGetValue(ItemKey(line.ItemCode), out var item))
                return item;
            return line.AccountCode != null && productIds.TryGetValue(AccountKey(export, line.AccountCode, sale), out var account) ? account : null;
        }

        var invoices = new List<JsonElement>();
        var expenses = new List<JsonElement>();
        var revenue = new List<JsonElement>();
        var owner = new List<JsonElement>();
        foreach (var document in resolved.Documents)
        {
            var key = BooksReading.NameKey(document.ContactName);
            if (document.IsSale)
                invoices.Add(InvoiceRow(document, customerIds.GetValueOrDefault(key, document.ContactName), l => ProductOf(l, true), resolved.CodeOf));
            else
                expenses.Add(BillRow(document, supplierIds.GetValueOrDefault(key, document.ContactName), l => ProductOf(l, false), resolved.CodeOf));
        }

        foreach (var split in resolved.Money)
        {
            var entry = split.Entry;
            var key = BooksReading.NameKey(entry.ContactName);
            if (split.Trading.Count > 0)
            {
                if (entry.MoneyIn)
                    revenue.Add(MoneyRow(entry, split.Trading, "customerId", customerIds.GetValueOrDefault(key), l => ProductOf(l, true), resolved.CodeOf));
                else
                    expenses.Add(MoneyRow(entry, split.Trading, "supplierId", supplierIds.GetValueOrDefault(key), l => ProductOf(l, false), resolved.CodeOf));
            }
            if (split.Owner.Count > 0)
                owner.Add(OwnerRow(entry, split.Owner));
        }

        void Add(SpreadsheetSheetType type, List<JsonElement> rows)
        {
            if (rows.Count > 0)
                plan.Chunks.Add(new LlmProcessedData { EntityType = type, Entities = rows, SourceRowsProcessed = rows.Count });
        }

        Add(SpreadsheetSheetType.Customers, customers);
        Add(SpreadsheetSheetType.Suppliers, suppliers);
        Add(SpreadsheetSheetType.Products, products);
        Add(SpreadsheetSheetType.Invoices, invoices);
        Add(SpreadsheetSheetType.Expenses, expenses);
        Add(SpreadsheetSheetType.Revenue, revenue);
        Add(SpreadsheetSheetType.OwnerMoney, owner);
        return plan;
    }

    /// <summary>Writes the plan to the company. <paramref name="label"/> names each kind of record in the results the user sees.</summary>
    public static BooksImportOutcome Run(CompanyData data, BooksImportPlan plan, SpreadsheetImportService service, ImportOptions options, Func<SpreadsheetSheetType, string> label)
    {
        var outcome = new BooksImportOutcome();

        // The chart's income and expense accounts become categories, so the books keep their headings even where no product uses one yet.
        var made = 0;
        foreach (var (name, type) in plan.Categories)
        {
            ImportLookup.FindOrCreateCategory(data, type, name, out var created);
            made += created ? 1 : 0;
        }
        if (made > 0)
            outcome.Results.Add(new SheetImportResult { SheetName = label(SpreadsheetSheetType.Categories), EntityType = nameof(SpreadsheetSheetType.Categories), Inserted = made });

        var invoicesBefore = data.Invoices.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var chunk in plan.Chunks)
            outcome.Results.Add(service.ImportProcessedEntities(data, [chunk], label(chunk.EntityType), options));
        SplitMixedTax(data, data.Invoices.Where(i => !invoicesBefore.Contains(i.Id)).ToList(), service.SalesTaxRules);

        if (plan.Export.OpeningBalance is { } opening && data.Settings.OpeningBalance == null)
        {
            data.Settings.OpeningBalance = new OpeningBalance { Amount = opening.Amount, Currency = CompanyCurrency(data), Date = opening.Date.Date };
            outcome.OpeningBalanceSet = true;
        }

        return outcome;
    }

    /// <summary>Gives each new invoice whose lines carry more than one code the tax parts of each code, which the import leaves out when one code cannot account for all the tax, and passes them to the invoice's sale.</summary>
    private static void SplitMixedTax(CompanyData data, List<Models.Transactions.Invoice> invoices, SalesTaxRulesService? rules)
    {
        var catalog = new TaxCodeCatalog(data, rules);
        foreach (var invoice in invoices.Where(i => i.TaxParts.Count == 0 && i.TaxAmount != 0 && InvoiceMath.HasTaxCodes(i.LineItems)))
        {
            var subtotal = InvoiceMath.Subtotal(invoice.LineItems);
            var discount = InvoiceMath.Discount(subtotal, invoice.DiscountAmount, invoice.DiscountIsPercent);
            var fee = InvoiceMath.CustomFee(subtotal, invoice.CustomFeeAmount, invoice.CustomFeeIsPercent);
            var parts = InvoiceMath.TaxParts(invoice.LineItems, discount, fee, invoice.ShippingAmount, id => catalog.Resolve(id, invoice.IssueDate), invoice.PricesIncludeTax);
            if (TaxPartMath.Tax(parts) == 0)
                continue;

            invoice.TaxParts = TaxPartMath.Tax(parts) == invoice.TaxAmount ? parts : TaxPartMath.ScaleChargedTo(parts, invoice.TaxAmount);
            foreach (var sale in data.Revenues.Where(r => r.InvoiceId == invoice.Id && r.TaxParts.Count == 0 && r.TaxAmount != 0))
                sale.TaxParts = TaxPartMath.ScaleChargedTo(invoice.TaxParts, sale.TaxAmount);
        }
    }

    private sealed record PlannedProduct(string Code, string Name, string Description, CategoryType Type, decimal Price, decimal Cost, string? Category, bool Inactive, string? ExistingId);

    /// <summary>A money entry split into the lines that are a sale or purchase, the owner's money, and what Argo Books has no place for.</summary>
    private sealed record MoneySplit(BooksMoneyEntry Entry, List<BooksLine> Trading, List<BooksLine> Owner);

    /// <summary>Who and what the move matches in the company, and which records come in, worked out the same way for the summary and the import.</summary>
    private sealed class Resolution
    {
        public required string? Country { get; init; }
        public required BooksExport Export { get; init; }
        public Dictionary<string, string?> Customers { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string?> Suppliers { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, PlannedProduct> Products { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<(string Name, CategoryType Type)> NewCategories { get; } = [];
        public List<BooksDocument> Documents { get; } = [];
        public List<MoneySplit> Money { get; } = [];
        public List<BooksLine> TaxedLines { get; } = [];
        public int OtherMovements { get; set; }

        public string? CodeOf(string? sourceCode) => BooksTaxCodes.Match(Export.Source, Country, sourceCode, Export.TaxRates);
    }

    private static string ItemKey(string code) => "item|" + code.Trim();

    private static string AccountKey(BooksExport export, string code, bool sale) => (sale ? "sale|" : "buy|") + export.AccountCode(code);

    private static Resolution Resolve(CompanyData data, BooksExport export)
    {
        var resolved = new Resolution { Country = Countries.Find(data.Settings.Company.Country)?.Code, Export = export };

        foreach (var document in export.Documents)
        {
            var comesIn = document.State == BooksDocumentState.Open || (document.State == BooksDocumentState.Draft && document.IsSale);
            if (comesIn && (document.Lines.Count > 0 || document.Total != 0))
                resolved.Documents.Add(document);
        }

        foreach (var entry in export.Money)
        {
            var trading = new List<BooksLine>();
            var ownerLines = new List<BooksLine>();
            foreach (var line in entry.Lines)
            {
                var accountClass = export.ClassOf(line.AccountCode);
                if (accountClass == BooksAccountClass.Equity)
                    ownerLines.Add(line);
                else if (accountClass == (entry.MoneyIn ? BooksAccountClass.Income : BooksAccountClass.Expense))
                    trading.Add(line);
                else
                    resolved.OtherMovements++;
            }
            if (trading.Count > 0 || ownerLines.Count > 0)
                resolved.Money.Add(new MoneySplit(entry, trading, ownerLines));
        }

        resolved.TaxedLines.AddRange(resolved.Documents.SelectMany(d => d.Lines).Concat(resolved.Money.SelectMany(m => m.Trading)));
        MatchPeople(data, export, resolved);
        PlanProducts(data, export, resolved);
        return resolved;
    }

    /// <summary>Finds the customers and suppliers already in the company by name, with the same matcher every import uses.</summary>
    private static void MatchPeople(CompanyData data, BooksExport export, Resolution resolved)
    {
        var names = new ImportNameMatcher(data);
        var customers = export.Contacts.Where(c => c.IsCustomer).ToList();
        var suppliers = export.Contacts.Where(c => c.IsSupplier).ToList();
        foreach (var contact in customers)
            names.CountRow(SpreadsheetSheetType.Customers, contact.Name);
        foreach (var contact in suppliers)
            names.CountRow(SpreadsheetSheetType.Suppliers, contact.Name);

        foreach (var contact in customers)
            resolved.Customers[BooksReading.NameKey(contact.Name)] = names.Existing(data.Customers, SpreadsheetSheetType.Customers, null, contact.Name)?.Id;
        foreach (var contact in suppliers)
            resolved.Suppliers[BooksReading.NameKey(contact.Name)] = names.Existing(data.Suppliers, SpreadsheetSheetType.Suppliers, null, contact.Name)?.Id;
    }

    /// <summary>Plans a product for each item, and one for each income or expense account a line posts to without an item, since Argo Books sorts sales and purchases into categories through their products.</summary>
    private static void PlanProducts(CompanyData data, BooksExport export, Resolution resolved)
    {
        string? AccountName(string? code) => export.Account(code) is { } account && account.Name.Length > 0 ? account.Name : null;

        foreach (var account in export.Accounts.Where(a => !a.Inactive && a.Class is BooksAccountClass.Income or BooksAccountClass.Expense))
        {
            var type = account.Class == BooksAccountClass.Income ? CategoryType.Revenue : CategoryType.Expense;
            if (!data.Categories.Any(c => c.Type == type && string.Equals(c.Name, account.Name, StringComparison.OrdinalIgnoreCase))
                && !resolved.NewCategories.Any(c => c.Type == type && string.Equals(c.Name, account.Name, StringComparison.OrdinalIgnoreCase)))
                resolved.NewCategories.Add((account.Name, type));
        }

        foreach (var item in export.Items)
        {
            var type = item.Sells || !item.Buys ? CategoryType.Revenue : CategoryType.Expense;
            var existing = data.Products.FirstOrDefault(p => p.Sku.Length > 0 && string.Equals(p.Sku, item.Code, StringComparison.OrdinalIgnoreCase))
                           ?? ImportLookup.FindProduct(data, item.Name, type);
            resolved.Products[ItemKey(item.Code)] = new PlannedProduct(item.Code, item.Name, item.Description, type, item.SalePrice ?? 0m, item.CostPrice ?? 0m,
                AccountName(type == CategoryType.Revenue ? item.SalesAccount : item.PurchaseAccount), item.Inactive, existing?.Id);
        }

        var lines = resolved.Documents.SelectMany(d => d.Lines.Select(l => (Line: l, Sale: d.IsSale)))
            .Concat(resolved.Money.SelectMany(m => m.Trading.Select(l => (Line: l, Sale: m.Entry.MoneyIn))));
        foreach (var (line, sale) in lines)
        {
            if (line.ItemCode != null && resolved.Products.ContainsKey(ItemKey(line.ItemCode)))
                continue;
            if (line.AccountCode == null || AccountName(line.AccountCode) is not { } name)
                continue;

            var key = AccountKey(export, line.AccountCode, sale);
            if (resolved.Products.ContainsKey(key))
                continue;
            var type = sale ? CategoryType.Revenue : CategoryType.Expense;
            resolved.Products[key] = new PlannedProduct("", name, "", type, 0m, 0m, name, false, ImportLookup.FindProduct(data, name, type)?.Id);
        }
    }

    private static string CompanyCurrency(CompanyData data) =>
        string.IsNullOrWhiteSpace(data.Settings.Localization.Currency) ? "USD" : data.Settings.Localization.Currency.ToUpperInvariant();

    private static bool IsPaid(BooksDocument document, decimal total) => document.AmountPaid is { } paid && paid >= total - 0.005m;

    private readonly record struct LineTotals(decimal Subtotal, decimal Discount, decimal Total);

    /// <summary>A line's amount before tax. A line below zero, such as a discount written as a line, comes off the total instead, as Argo Books has no negative lines.</summary>
    private static decimal BeforeTax(BooksLine line, bool pricesIncludeTax) => pricesIncludeTax ? line.Amount - line.Tax : line.Amount;

    private static LineTotals Totals(IEnumerable<BooksLine> lines, bool pricesIncludeTax, decimal freight, decimal tax)
    {
        decimal subtotal = 0, discount = 0;
        foreach (var line in lines)
        {
            var amount = BeforeTax(line, pricesIncludeTax);
            if (amount < 0)
                discount -= amount;
            else
                subtotal += amount;
        }

        discount = Math.Min(discount, subtotal);
        return new LineTotals(subtotal, discount, Math.Max(0m, subtotal - discount + freight) + tax);
    }

    private static JsonArray LineRows(IEnumerable<BooksLine> lines, bool pricesIncludeTax, Func<BooksLine, string?> productOf, Func<string?, string?> codeOf)
    {
        var rows = new JsonArray();
        foreach (var line in lines)
        {
            var amount = BeforeTax(line, pricesIncludeTax);
            if (amount < 0)
                continue;

            var quantity = line.Quantity <= 0 ? 1m : line.Quantity;
            var unit = line.UnitPrice;
            var discount = line.Discount;
            // Prices that held the tax, or figures that do not agree, are written as the line's own amount spread over its quantity.
            if (pricesIncludeTax || Math.Abs(Math.Round(quantity * unit - discount, 2, MidpointRounding.AwayFromZero) - amount) > 0.01m)
            {
                unit = Math.Round(amount / quantity, 6, MidpointRounding.AwayFromZero);
                discount = 0m;
            }

            var row = new JsonObject
            {
                ["description"] = line.Description,
                ["quantity"] = quantity,
                ["unitPrice"] = unit,
                ["discount"] = discount
            };
            if (productOf(line) is { } productId)
                row["productId"] = productId;
            if (codeOf(line.TaxCode) is { } code)
                row["taxCodeId"] = code;
            rows.Add(row);
        }

        return rows;
    }

    /// <summary>The Argo Books code most of the amount is taxed under, which a sale or purchase carries as its own.</summary>
    private static string? MainCode(IEnumerable<BooksLine> lines, bool pricesIncludeTax, Func<string?, string?> codeOf) =>
        lines.Select(l => (Code: codeOf(l.TaxCode), Amount: BeforeTax(l, pricesIncludeTax)))
            .Where(l => l.Code != null && l.Amount > 0)
            .GroupBy(l => l.Code!)
            .OrderByDescending(g => g.Sum(l => l.Amount))
            .Select(g => g.Key)
            .FirstOrDefault();

    /// <summary>What a sale or purchase is called: its first line, else who it was with.</summary>
    private static string Describe(IReadOnlyList<BooksLine> lines, string fallback) =>
        lines.Select(l => l.Description.Trim()).FirstOrDefault(d => d.Length > 0) ?? fallback;

    private static string Day(DateTime date) => date.Date.ToString("yyyy-MM-dd'T'00:00:00", CultureInfo.InvariantCulture);

    private static JsonElement Element(JsonObject row) => JsonDocument.Parse(row.ToJsonString()).RootElement.Clone();

    private static void AddText(JsonObject row, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            row[name] = value.Trim();
    }

    private static JsonObject Address(BooksContact contact) => new()
    {
        ["street"] = contact.Street,
        ["city"] = contact.City,
        ["state"] = contact.Region,
        ["zipCode"] = contact.PostalCode,
        ["country"] = contact.Country
    };

    private static JsonElement CustomerRow(string id, BooksContact contact)
    {
        var row = new JsonObject { ["id"] = id, ["name"] = contact.Name.Trim() };
        AddText(row, "email", contact.Email);
        AddText(row, "phone", contact.Phone);
        AddText(row, "notes", contact.Notes);
        AddText(row, "taxNumber", contact.TaxNumber);
        if (new[] { contact.Street, contact.City, contact.Region, contact.PostalCode, contact.Country }.Any(p => p.Length > 0))
            row["address"] = Address(contact);
        if (contact.Inactive)
            row["status"] = nameof(EntityStatus.Inactive);
        return Element(row);
    }

    private static JsonElement SupplierRow(string id, BooksContact contact)
    {
        var row = new JsonObject { ["id"] = id, ["name"] = contact.Name.Trim() };
        AddText(row, "email", contact.Email);
        AddText(row, "phone", contact.Phone);
        AddText(row, "contactPerson", contact.ContactPerson);
        AddText(row, "website", contact.Website);
        AddText(row, "notes", contact.Notes);
        AddText(row, "taxNumber", contact.TaxNumber);
        if (new[] { contact.Street, contact.City, contact.Region, contact.PostalCode, contact.Country }.Any(p => p.Length > 0))
            row["address"] = Address(contact);
        return Element(row);
    }

    private static JsonElement ProductRow(string id, PlannedProduct product)
    {
        var row = new JsonObject
        {
            ["id"] = id,
            ["name"] = product.Name,
            ["itemType"] = "Product",
            ["type"] = product.Type.ToString(),
            ["unitPrice"] = product.Price,
            ["costPrice"] = product.Cost
        };
        AddText(row, "sku", product.Code);
        AddText(row, "description", product.Description);
        AddText(row, "categoryName", product.Category);
        if (product.Inactive)
            row["status"] = nameof(EntityStatus.Inactive);
        return Element(row);
    }

    private static JsonElement InvoiceRow(BooksDocument document, string customerId, Func<BooksLine, string?> productOf, Func<string?, string?> codeOf)
    {
        var totals = Totals(document.Lines, document.PricesIncludeTax, document.Freight, document.Tax);
        var row = new JsonObject
        {
            ["invoiceNumber"] = document.Number,
            ["customerId"] = customerId,
            ["issueDate"] = Day(document.Date),
            ["dueDate"] = Day(document.DueDate ?? document.Date),
            ["lineItems"] = LineRows(document.Lines, document.PricesIncludeTax, productOf, codeOf),
            ["subtotal"] = totals.Subtotal,
            ["discountAmount"] = totals.Discount,
            ["discountIsPercent"] = false,
            ["shippingAmount"] = document.Freight,
            ["taxAmount"] = document.Tax,
            ["pricesIncludeTax"] = false,
            ["total"] = totals.Total,
            ["amountPaid"] = Math.Min(totals.Total, Math.Max(0m, document.AmountPaid ?? 0m)),
            ["status"] = document.State == BooksDocumentState.Draft ? nameof(InvoiceStatus.Draft) : nameof(InvoiceStatus.Sent)
        };
        if (document.Number.Length == 0)
            row["invoiceNumber"] = $"{document.ContactName.Trim()} {document.Date:yyyy-MM-dd}";
        AddText(row, "originalCurrency", document.Currency);
        return Element(row);
    }

    /// <summary>A bill as an expense. One paid in full is paid on the day it is dated, as the exports give no payment dates; any other is owed from its due date.</summary>
    private static JsonElement BillRow(BooksDocument document, string supplierId, Func<BooksLine, string?> productOf, Func<string?, string?> codeOf)
    {
        var totals = Totals(document.Lines, document.PricesIncludeTax, document.Freight, document.Tax);
        var row = new JsonObject
        {
            ["date"] = Day(document.Date),
            ["supplierId"] = supplierId,
            ["description"] = Describe(document.Lines, document.ContactName.Trim()),
            ["lineItems"] = LineRows(document.Lines, document.PricesIncludeTax, productOf, codeOf),
            ["quantity"] = 1,
            ["unitPrice"] = totals.Subtotal,
            ["amount"] = totals.Subtotal,
            ["discount"] = totals.Discount,
            ["shippingCost"] = document.Freight,
            ["taxAmount"] = document.Tax,
            ["pricesIncludeTax"] = false,
            ["total"] = totals.Total,
            ["paymentMethod"] = nameof(PaymentMethod.Other)
        };
        AddText(row, "referenceNumber", document.Reference.Length > 0 ? document.Reference : document.Number);
        AddText(row, "taxCodeId", MainCode(document.Lines, document.PricesIncludeTax, codeOf));
        AddText(row, "originalCurrency", document.Currency);
        if (!IsPaid(document, totals.Total))
            row["dueDate"] = Day(document.DueDate is { } due && due >= document.Date ? due : document.Date);
        return Element(row);
    }

    /// <summary>Money spent or received straight from the bank, as an expense or a paid sale.</summary>
    private static JsonElement MoneyRow(BooksMoneyEntry entry, List<BooksLine> lines, string personField, string? personId, Func<BooksLine, string?> productOf, Func<string?, string?> codeOf)
    {
        var tax = lines.Sum(l => l.Tax);
        var totals = Totals(lines, false, 0m, tax);
        var row = new JsonObject
        {
            ["date"] = Day(entry.Date),
            ["description"] = Describe(lines, entry.Memo.Length > 0 ? entry.Memo : entry.ContactName.Trim()),
            ["lineItems"] = LineRows(lines, false, productOf, codeOf),
            ["quantity"] = 1,
            ["unitPrice"] = totals.Subtotal,
            ["amount"] = totals.Subtotal,
            ["discount"] = totals.Discount,
            ["taxAmount"] = tax,
            ["pricesIncludeTax"] = false,
            ["total"] = totals.Total,
            ["paymentMethod"] = nameof(PaymentMethod.Other)
        };
        if (entry.MoneyIn)
            row["paymentStatus"] = nameof(RevenuePaymentStatus.Paid);
        AddText(row, personField, personId);
        AddText(row, "referenceNumber", entry.Reference);
        AddText(row, "taxCodeId", MainCode(lines, false, codeOf));
        AddText(row, "originalCurrency", entry.Currency);
        return Element(row);
    }

    /// <summary>Money the owner put in or took out, from lines posted to an owner's equity account.</summary>
    private static JsonElement OwnerRow(BooksMoneyEntry entry, List<BooksLine> lines)
    {
        var row = new JsonObject
        {
            ["date"] = Day(entry.Date),
            ["direction"] = entry.MoneyIn ? nameof(OwnerMoneyDirection.In) : nameof(OwnerMoneyDirection.Out),
            ["amount"] = Math.Abs(lines.Sum(l => l.Amount + l.Tax)),
            ["description"] = Describe(lines, entry.Memo)
        };
        AddText(row, "currency", entry.Currency);
        return Element(row);
    }
}
