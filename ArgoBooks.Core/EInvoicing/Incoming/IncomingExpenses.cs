using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.EInvoicing.Incoming;

/// <summary>What the owner picked in the incoming window before adding an invoice as an expense.</summary>
public sealed class IncomingExpenseChoices
{
    /// <summary>The supplier the expense is from, or null to add one made from the invoice.</summary>
    public string? SupplierId { get; init; }

    /// <summary>The expense category the invoice's new items go in, or null to leave them without one.</summary>
    public string? CategoryId { get; init; }

    /// <summary>The tax code every line takes when the invoice has one VAT rate, or null to match each line's rate.</summary>
    public string? TaxCodeId { get; init; }

    public PaymentMethod PaymentMethod { get; init; } = PaymentMethod.BankTransfer;
}

/// <summary>An expense added from a supplier's e-invoice, with everything made for it, so it can be taken back and put back.</summary>
public sealed class IncomingExpenseResult
{
    public required IncomingEInvoice Item { get; init; }
    public required Expense Expense { get; init; }
    public required Receipt Receipt { get; init; }
    public Supplier? NewSupplier { get; init; }
    public List<Product> NewProducts { get; init; } = [];
    public IncomingEInvoiceStatus PreviousStatus { get; init; }

    public void Undo(CompanyData data)
    {
        data.Expenses.RemoveRecord(Expense);
        data.Receipts.RemoveRecord(Receipt);
        foreach (var product in NewProducts)
            data.Products.RemoveRecord(product);
        if (NewSupplier != null)
            data.Suppliers.RemoveRecord(NewSupplier);
        UsdConversion.Set(data, UsdConversion.KeyOf(Expense), null);
        Item.Status = PreviousStatus;
        Item.ExpenseId = null;
        data.MarkAsModified();
    }

    public void Redo(CompanyData data)
    {
        if (NewSupplier != null)
            data.Suppliers.RestoreRecord(NewSupplier);
        foreach (var product in NewProducts)
            data.Products.RestoreRecord(product);
        data.Expenses.RestoreRecord(Expense);
        data.Receipts.RestoreRecord(Receipt);
        UsdConversion.Requeue(data, Expense);
        Item.Status = IncomingEInvoiceStatus.AddedAsExpense;
        Item.ExpenseId = Expense.Id;
        data.MarkAsModified();
    }
}

/// <summary>Turns a supplier's e-invoice into an expense: supplier matched or made, its lines and VAT, and the original file kept on it.</summary>
public static class IncomingExpenses
{
    /// <summary>What the side panel starts with: the matched supplier, its usual category, the code for the invoice's rate, and a bank transfer.</summary>
    public static IncomingExpenseChoices Suggest(CompanyData data, IncomingEInvoice item, EInvoiceDocument? document, SalesTaxRulesService? rules = null)
    {
        var supplier = IncomingEInvoices.MatchSupplier(data, item.SupplierTaxId, item.SupplierName).Supplier;
        return new IncomingExpenseChoices
        {
            SupplierId = supplier?.Id,
            CategoryId = SuggestedCategory(data, supplier?.Id),
            TaxCodeId = document != null && HasOneRate(document) ? CodeFor(data, document, document.VatBreakdown.FirstOrDefault(), rules)?.Id : null,
            PaymentMethod = PaymentMethod.BankTransfer
        };
    }

    /// <summary>The category of the items on the supplier's latest expense, or null.</summary>
    public static string? SuggestedCategory(CompanyData data, string? supplierId)
    {
        if (supplierId == null)
            return null;
        return data.Expenses.Where(e => e.SupplierId == supplierId)
            .OrderByDescending(e => e.Date)
            .SelectMany(e => e.LineItems)
            .Select(l => l.ProductId == null ? null : data.GetProduct(l.ProductId)?.CategoryId)
            .FirstOrDefault(c => c != null && data.Categories.Any(cat => cat.Id == c && cat.Type == CategoryType.Expense));
    }

    /// <summary>Whether every VAT row of the invoice has the same category and rate, so one tax code fits it all.</summary>
    public static bool HasOneRate(EInvoiceDocument document) =>
        document.VatBreakdown.Select(v => (v.Category, v.Rate)).Distinct().Count() <= 1;

    /// <summary>The purchase tax codes the company can pick from on the invoice's date.</summary>
    public static IReadOnlyList<ResolvedTaxCode> PurchaseCodes(CompanyData data, DateTime date, SalesTaxRulesService? rules = null) =>
        new TaxCodeCatalog(data, rules).ForPurchases(date);

    /// <summary>The purchase code that charges what one VAT row of the invoice charges, or null when none does.</summary>
    public static ResolvedTaxCode? CodeFor(CompanyData data, EInvoiceDocument document, EInvoiceVatBreakdown? row, SalesTaxRulesService? rules = null)
    {
        if (row == null)
            return null;
        var date = DateOf(document, null);
        var home = EInvoiceCountries.Of(data) is { } country ? EInvoiceCountries.IsoCode(country) : null;
        var codes = PurchaseCodes(data, date, rules)
            .OrderByDescending(c => string.Equals(c.Country, home, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return row.Category switch
        {
            EInvoiceVatCategories.ReverseCharge or EInvoiceVatCategories.IntraCommunity =>
                codes.FirstOrDefault(c => c.Treatment == TaxTreatment.ReverseCharge),
            EInvoiceVatCategories.Exempt => codes.FirstOrDefault(c => c.Treatment == TaxTreatment.Exempt),
            EInvoiceVatCategories.Zero => codes.FirstOrDefault(c => c.Treatment == TaxTreatment.ZeroRated),
            EInvoiceVatCategories.OutOfScope or EInvoiceVatCategories.Export => codes.FirstOrDefault(c => c.Treatment == TaxTreatment.OutOfScope),
            _ => codes.Where(c => c.Treatment is TaxTreatment.Standard or TaxTreatment.Reduced or TaxTreatment.PartlyClaimable && c.Percent == row.Rate)
                .OrderBy(c => c.Treatment)
                .FirstOrDefault()
        };
    }

    /// <summary>Adds the invoice as an expense with the owner's choices, and returns what was made so it can be undone.</summary>
    public static IncomingExpenseResult Add(CompanyData data, IncomingEInvoice item, IncomingExpenseChoices choices, SalesTaxRulesService? rules = null,
        Func<string, DateTime, decimal?>? rateFor = null)
    {
        var document = IncomingEInvoices.Read(item)
                       ?? throw new InvalidOperationException("Only an invoice Argo Books can read is added as an expense.");
        var date = DateOf(document, item);

        Supplier? newSupplier = null;
        var supplier = choices.SupplierId == null ? null : data.GetSupplier(choices.SupplierId);
        if (supplier == null)
        {
            newSupplier = supplier = IncomingEInvoices.NewSupplier(data, item, document);
            data.Suppliers.Add(newSupplier);
        }

        var catalog = new TaxCodeCatalog(data, rules);
        var chosen = choices.TaxCodeId == null ? null : catalog.Resolve(choices.TaxCodeId, date);
        ResolvedTaxCode? CodeOf(string category, decimal? rate) =>
            chosen ?? CodeFor(data, document, new EInvoiceVatBreakdown { Category = category, Rate = rate ?? 0m }, rules);

        var newProducts = new List<Product>();
        var lines = document.Lines.Select(line => LineFor(data, line, choices.CategoryId, supplier.Id, CodeOf(line.VatCategory, line.VatRate), newProducts)).ToList();
        if (lines.Count == 0)
            lines.Add(new LineItem { Description = InvoiceText(item), Quantity = 1, UnitPrice = document.Totals.LineNetTotal });

        var charges = document.VatBreakdown
            .Select(v => (Code: CodeOf(v.Category, v.Rate), v.TaxableAmount))
            .Where(c => c.Code != null)
            .Select(c => (Code: c.Code!, Amount: c.TaxableAmount))
            .ToList();
        var main = charges.OrderByDescending(c => Math.Abs(c.Amount)).Select(c => c.Code).FirstOrDefault();
        var codes = charges.Select(c => c.Code.Id).Distinct().Count();
        if (codes <= 1)
            foreach (var line in lines)
                line.TaxCodeId = null;

        var totals = document.Totals;
        var tax = totals.TaxTotal;
        var expense = new Expense
        {
            Id = new IdGenerator(data).NextExpenseId(date),
            Date = date,
            SupplierId = supplier.Id,
            Description = lines.Select(l => l.Description).FirstOrDefault(d => !string.IsNullOrWhiteSpace(d)) ?? InvoiceText(item),
            LineItems = lines,
            Quantity = lines.Sum(l => l.Quantity),
            UnitPrice = lines.Count > 0 ? lines.Average(l => l.UnitPrice) : 0m,
            Amount = totals.LineNetTotal,
            Discount = totals.AllowanceTotal,
            Fee = totals.ChargeTotal + totals.Rounding,
            TaxRate = totals.TaxExclusive > 0 ? Math.Round(tax / totals.TaxExclusive * 100m, 3, MidpointRounding.AwayFromZero) : 0m,
            TaxAmount = tax,
            TaxCodeId = main?.Id,
            TaxParts = charges.Count == 0 ? [] : TaxPartMath.ScaleChargedTo(TaxPartMath.ComputeAll(charges, amountsIncludeTax: false), tax),
            SupplyPlace = main == null ? null : new SupplyPlace { Country = main.Country, Region = main.Region },
            Total = totals.TaxInclusive + totals.Rounding,
            PaymentMethod = choices.PaymentMethod,
            DueDate = document.DueDate?.ToDateTime(TimeOnly.MinValue),
            ReferenceNumber = document.Number,
            Notes = item.SystemId == null ? InvoiceText(item) : $"{InvoiceText(item)} · {item.SystemId}",
            OriginalCurrency = string.IsNullOrWhiteSpace(item.Currency) ? document.Currency : item.Currency,
            CreatedAt = Issuing.EInvoiceIssuer.Clock.GetUtcNow().UtcDateTime,
            UpdatedAt = Issuing.EInvoiceIssuer.Clock.GetUtcNow().UtcDateTime
        };

        var receipt = IncomingEInvoices.ReceiptFor(data, item, expense);
        expense.ReceiptId = receipt.Id;
        data.Expenses.Add(expense);
        data.Receipts.Add(receipt);
        UsdConversion.Apply(data, expense, (rateFor ?? ((currency, day) => UsdConversion.CachedRate(currency, day)))(expense.OriginalCurrency, date));

        var previous = item.Status;
        item.Status = IncomingEInvoiceStatus.AddedAsExpense;
        item.ExpenseId = expense.Id;
        data.MarkAsModified();
        return new IncomingExpenseResult
        {
            Item = item, Expense = expense, Receipt = receipt, NewSupplier = newSupplier, NewProducts = newProducts, PreviousStatus = previous
        };
    }

    /// <summary>The words the expense keeps to name the supplier's invoice, such as "Invoice FV 2026/12/0457".</summary>
    public static string InvoiceText(IncomingEInvoice item) => $"Invoice {item.Number}".Trim();

    private static DateTime DateOf(EInvoiceDocument document, IncomingEInvoice? item) =>
        document.IssueDate != default ? document.IssueDate.ToDateTime(TimeOnly.MinValue) : (item?.IssueDate ?? item?.ReceivedAt ?? DateTime.Today).Date;

    // A line's item is a product of the same name when there is one, or a new product in the chosen category.
    private static LineItem LineFor(CompanyData data, EInvoiceLine line, string? categoryId, string supplierId, ResolvedTaxCode? code, List<Product> newProducts)
    {
        var name = (string.IsNullOrWhiteSpace(line.Name) ? line.Description ?? string.Empty : line.Name).Trim();
        var quantity = line.Quantity == 0 ? 1m : line.Quantity;
        var unitPrice = Math.Round(line.NetAmount / quantity, 6);
        var product = data.Products.FirstOrDefault(p => p.Type == CategoryType.Expense && string.Equals(p.Name.Trim(), name, StringComparison.OrdinalIgnoreCase))
                      ?? newProducts.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        if (product == null && categoryId != null && name.Length > 0 && !data.Products.Any(p => string.Equals(p.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)))
        {
            product = new Product
            {
                Id = new IdGenerator(data).NextProductId(),
                Name = name.Length > 100 ? name[..100] : name,
                CategoryId = categoryId,
                Type = CategoryType.Expense,
                ItemType = "Service",
                CostPrice = unitPrice,
                SupplierId = supplierId,
                CreatedAt = Issuing.EInvoiceIssuer.Clock.GetUtcNow().UtcDateTime,
                UpdatedAt = Issuing.EInvoiceIssuer.Clock.GetUtcNow().UtcDateTime
            };
            data.Products.Add(product);
            newProducts.Add(product);
        }

        return new LineItem
        {
            ProductId = product?.Id,
            Description = name,
            Quantity = quantity,
            UnitPrice = unitPrice,
            UnitCode = line.UnitCode is "C62" or "H87" or "EA" ? null : line.UnitCode,
            TaxCodeId = code?.Id
        };
    }
}
