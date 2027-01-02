using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>Writes each Square location's day as one sale with its refunds and card fees, replacing what an earlier sync wrote for that day.</summary>
public class SquareImporter(SalesTaxRulesService? rules = null)
{
    public const string CustomerName = "Square";
    public const string SupplierName = "Square";
    public const string SalesCategoryName = "Square sales";
    public const string TipsCategoryName = "Tips";
    public const string FeesCategoryName = "Card processing fees";
    public const string TipsProductName = "Tips";
    public const string FeesProductName = "Square card fees";
    public const string RefundNotePrefix = "Square refunds ";

    private const string ReferencePrefix = "SQUARE-";

    private readonly SalesTaxRulesService _rules = rules ?? SalesTaxRulesService.Shared;

    private sealed class TakenIds(CompanyData data)
    {
        public readonly HashSet<string> Customers = IdGenerator.TakenSet(data.Customers.Select(c => c.Id));
        public readonly HashSet<string> Suppliers = IdGenerator.TakenSet(data.Suppliers.Select(s => s.Id));
        public readonly HashSet<string> Products = IdGenerator.TakenSet(data.Products.Select(p => p.Id));
        public readonly HashSet<string> Expenses = IdGenerator.TakenSet(data.Expenses.Select(e => e.Id));
        public readonly HashSet<string> Revenues = IdGenerator.TakenSet(data.Revenues.Select(r => r.Id));
        public readonly HashSet<string> Returns = IdGenerator.TakenSet(data.Returns.Select(r => r.Id));
    }

    private enum Kind { Sales, Tips, Fees }

    private TakenIds _taken = null!;
    private TaxCodeCatalog _catalog = null!;
    private SquareTaxCodes _taxCodes = null!;
    private string? _customerId;
    private string? _supplierId;
    private readonly Dictionary<Kind, string> _categoryIds = [];

    /// <summary>Writes the preview's days and stores its payouts so Bank Matching sets their deposits aside.</summary>
    public void Import(CompanyData data, SquareSyncPreview preview, SquareImportCreation creation)
    {
        _taken = new TakenIds(data);
        _catalog = new TaxCodeCatalog(data, _rules);
        _taxCodes = new SquareTaxCodes(data, _catalog, _rules);
        _customerId = null;
        _supplierId = null;
        _categoryIds.Clear();

        var currency = ImportLookup.NormalizeCurrency(preview.Currency);
        foreach (var day in preview.Days)
        {
            if (day.Detail is not { } detail)
                continue;
            var removedId = ReplaceDay(data, day.Date, detail.LocationId, creation);
            ImportDay(data, day, detail, currency, removedId, creation);
        }

        var square = data.Settings.Integrations.Square;
        foreach (var payout in preview.Payouts)
        {
            if (square.ImportedPayouts.Any(p => p.PayoutId == payout.Id))
                continue;
            var payoutCurrency = ImportLookup.NormalizeCurrency(payout.Currency, currency);
            var record = new SquarePayoutRecord
            {
                PayoutId = payout.Id,
                AmountCents = ArgoMoney.ToMinorUnits(payout.Amount, payoutCurrency),
                Currency = payoutCurrency,
                ArrivalDate = payout.ArrivalDate.Date
            };
            square.ImportedPayouts.Add(record);
            creation.Payouts.Add(record);
        }

        if (creation.AnyCreated) data.MarkAsModified();
    }

    /// <summary>The reference every record of a location's day carries, such as SQUARE-20261228-LFORT8QZ3.</summary>
    public static string Reference(DateTime date, string locationId) =>
        ReferencePrefix + date.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + "-" + locationId;

    /// <summary>Whether the Square sync wrote the record, as against one that only carries a Square-like reference.</summary>
    public static bool IsSquareRecord(Transaction t) =>
        t.ReferenceNumber.StartsWith(ReferencePrefix, StringComparison.Ordinal)
        && (t.ImportSource == ImportTracking.Square || t.Notes == ImportTracking.SquareNote);

    /// <summary>The Square sync's sale and expenses for a location's day and the returns on that sale.</summary>
    public static (List<Revenue> Revenues, List<Expense> Expenses, List<Return> Returns) RecordsOn(CompanyData data, DateTime date, string locationId)
    {
        var reference = Reference(date, locationId);
        bool OnDay(Transaction t) => t.ReferenceNumber == reference && IsSquareRecord(t);

        var revenues = data.Revenues.Where(OnDay).ToList();
        var revenueIds = revenues.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var expenses = data.Expenses.Where(OnDay).ToList();
        var returns = data.Returns.Where(r => r.ReturnType != "Expense" && revenueIds.Contains(r.OriginalTransactionId)).ToList();
        return (revenues, expenses, returns);
    }

    /// <summary>Whether the books hold a sale or expense the sync wrote for the location's day.</summary>
    public static bool HasRecords(CompanyData data, DateTime date, string locationId)
    {
        var reference = Reference(date, locationId);
        return data.Revenues.Any(r => r.ReferenceNumber == reference && IsSquareRecord(r))
               || data.Expenses.Any(e => e.ReferenceNumber == reference && IsSquareRecord(e));
    }

    /// <summary>Takes the day's earlier Square records out and returns the removed sale's id, so the new sale keeps it.</summary>
    private static string? ReplaceDay(CompanyData data, DateTime date, string locationId, SquareImportCreation creation)
    {
        var (revenues, expenses, returns) = RecordsOn(data, date, locationId);
        if (revenues.Count == 0 && expenses.Count == 0)
            return null;

        creation.UpdatedDays++;
        creation.Replace(data, revenues, expenses, returns);
        return revenues.FirstOrDefault()?.Id;
    }

    private void ImportDay(CompanyData data, SquareDay day, SquareDayDetail detail, string currency, string? removedId, SquareImportCreation creation)
    {
        var reference = Reference(day.Date, detail.LocationId);
        Revenue? revenue = null;
        if (detail.Lines.Count > 0 || day.Tips != 0)
            revenue = AddRevenue(data, day, detail, currency, reference, removedId, creation);

        if (detail.RefundTotal > 0)
        {
            if (revenue != null && detail.RefundTotal <= revenue.Total)
                AddReturn(data, day.Date, detail.RefundTotal, day.RefundTax, revenue, creation);
            else
                AddRefundExpense(data, day, detail, currency, reference, creation);
        }

        if (day.CardFees != 0)
            AddFeeExpense(data, day, currency, reference, creation);
    }

    private Revenue AddRevenue(
        CompanyData data, SquareDay day, SquareDayDetail detail, string currency, string reference, string? removedId, SquareImportCreation creation)
    {
        var date = day.Date;
        var square = data.Settings.Integrations.Square;
        var noTax = IntegrationTaxCodes.HomeNoTax(data, _catalog, _rules, date, creation.TaxCodes);
        var parts = new List<RecordedTaxPart>();
        var groupTax = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var groupCode = new Dictionary<string, string?>(StringComparer.Ordinal);
        var lines = new List<LineItem>();

        foreach (var group in detail.Lines.GroupBy(l => string.Join("\n", l.Taxes.Select(t => t.Key))))
        {
            var taxes = group.First().Taxes.Select(t => detail.Taxes.FirstOrDefault(x => x.Key == t.Key) ?? new SquareTaxRate(t.Key, "Tax", 0m)).ToList();
            var (code, paired) = taxes.Count == 0 ? (null, []) : _taxCodes.For(taxes, square.TaxCodes, date);
            var codeId = taxes.Count == 0 ? noTax : code?.Id;
            groupCode[group.Key] = codeId;
            groupTax[group.Key] = group.Sum(l => l.Tax);

            foreach (var line in group)
            {
                var subtotal = LineItem.SubtotalOf(line.Quantity, line.UnitPrice, line.Discount);
                lines.Add(new LineItem
                {
                    ProductId = ResolveProduct(data, line.ProductName, line.IsServiceCharge ? "Service" : "Product", creation),
                    Description = line.Description,
                    Quantity = line.Quantity,
                    UnitPrice = line.UnitPrice,
                    Discount = line.Discount,
                    // The rate is the line's own tax over its amount, so the line's tax is what Square charged.
                    TaxRate = subtotal > 0 ? line.Tax / subtotal : 0m,
                    TaxCodeId = codeId
                });

                for (var i = 0; i < taxes.Count; i++)
                {
                    if (paired[i] is not { } part)
                        continue;
                    var amount = line.Taxes.FirstOrDefault(t => t.Key == taxes[i].Key)?.Amount ?? 0m;
                    AddPart(parts, part, taxes[i].Percent, subtotal, amount);
                }
            }
        }

        // A tip the customer chooses to give carries no sales tax.
        if (day.Tips != 0)
            lines.Add(new LineItem
            {
                ProductId = ResolveTipsProduct(data, creation),
                Description = TipsProductName,
                Quantity = 1,
                UnitPrice = day.Tips,
                TaxRate = 0,
                TaxCodeId = noTax
            });

        var subtotalAll = lines.Sum(l => l.Subtotal);
        var tax = detail.Lines.Sum(l => l.Tax);
        var discount = detail.OrderDiscount;
        var quantity = detail.Lines.Sum(l => l.Quantity);
        var largest = groupTax.Where(g => g.Value != 0).OrderByDescending(g => g.Value).Select(g => (string?)g.Key).FirstOrDefault();
        var home = BlocDistanceSales.HomePlace(data, _rules);

        var revenue = new Revenue
        {
            // Reusing the replaced sale's id keeps anything that points at the sale pointing at it.
            Id = removedId ?? new IdGenerator(data).NextRevenueId(date, _taken.Revenues),
            Date = date,
            Description = $"Square sales, {day.LocationName}",
            CustomerId = ResolveCustomer(data, creation),
            LineItems = lines,
            Quantity = quantity > 0 ? quantity : 1,
            UnitPrice = quantity > 0 ? Math.Round(subtotalAll / quantity, 2, MidpointRounding.AwayFromZero) : subtotalAll,
            Amount = subtotalAll,
            Subtotal = subtotalAll,
            Discount = discount,
            TaxAmount = tax,
            TaxRate = InvoiceMath.CodedTaxRate(subtotalAll - discount, tax, pricesIncludeTax: false),
            TaxCodeId = largest != null ? groupCode[largest] : noTax,
            TaxParts = parts,
            SupplyPlace = new SupplyPlace { Country = home.Country, Region = home.Region },
            PricesIncludeTax = false,
            Total = subtotalAll - discount + tax,
            ReferenceNumber = reference,
            PaymentMethod = PaymentMethod.Square,
            Notes = ImportTracking.SquareNote,
            ImportSource = ImportTracking.Square,
            OriginalCurrency = currency,
            PaymentStatus = RevenuePaymentStatus.Paid
        };
        UsdConversion.Apply(data, revenue, UsdConversion.CachedRate(currency, date));
        data.Revenues.Add(revenue);
        creation.Revenues.Add(revenue);
        return revenue;
    }

    private static void AddPart(List<RecordedTaxPart> parts, ResolvedPart paired, decimal percent, decimal taxable, decimal amount)
    {
        if (parts.FirstOrDefault(p => p.AgencyId == paired.AgencyId && p.PartId == paired.PartId) is { } existing)
        {
            existing.Taxable += taxable;
            existing.Amount += amount;
            return;
        }

        parts.Add(new RecordedTaxPart
        {
            AgencyId = paired.AgencyId,
            PartId = paired.PartId,
            Name = paired.Name,
            Percent = percent,
            Taxable = taxable,
            Amount = amount,
            ClaimableShare = 1
        });
    }

    private void AddReturn(CompanyData data, DateTime date, decimal refund, decimal refundTax, Revenue revenue, SquareImportCreation creation)
    {
        var ret = new Return
        {
            Id = new IdGenerator(data).NextReturnId(_taken.Returns),
            OriginalTransactionId = revenue.Id,
            ReturnType = "Customer",
            CustomerId = revenue.CustomerId ?? string.Empty,
            ReturnDate = date,
            RefundAmount = refund,
            RefundTax = refundTax,
            Status = ReturnStatus.Completed,
            Notes = RefundNotePrefix + date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        };
        // Refunds as large as the day's sales take back every line, so the sale reads as returned in full.
        if (refund >= revenue.Total)
            ret.Items = TransactionReturns.LinesOf(data, revenue)
                .Where(l => l.Remaining > 0)
                .Select(l => new ReturnItem { ProductId = l.Item.ProductId ?? "", Quantity = l.Remaining, LineIndex = l.Index })
                .ToList();
        data.Returns.Add(ret);
        ReturnRefunds.Record(data, ret);
        creation.Returns.Add(ret);
    }

    /// <summary>Refunds on a day with no sale to return them against, as an expense that gives the refunded tax back under the seller's main Square tax.</summary>
    private void AddRefundExpense(CompanyData data, SquareDay day, SquareDayDetail detail, string currency, string reference, SquareImportCreation creation)
    {
        var date = day.Date;
        var total = detail.RefundTotal;
        var tax = day.RefundTax;
        var code = tax > 0 ? MainCode(data, date) : null;
        if (code == null)
            tax = 0m;
        var amount = total - tax;
        var noTax = IntegrationTaxCodes.HomeNoTax(data, _catalog, _rules, date, creation.TaxCodes);

        var expense = new Expense
        {
            Id = new IdGenerator(data).NextExpenseId(date, _taken.Expenses),
            Date = date,
            Description = $"Square refunds, {day.LocationName}",
            SupplierId = ResolveSupplier(data, creation),
            Quantity = 1,
            UnitPrice = amount,
            Amount = amount,
            TaxAmount = tax,
            TaxRate = InvoiceMath.CodedTaxRate(amount, tax, pricesIncludeTax: false),
            TaxCodeId = code?.Id ?? noTax,
            TaxParts = code != null ? TaxPartMath.SplitSaved(code, amount, tax) : [],
            Total = total,
            ReferenceNumber = reference,
            PaymentMethod = PaymentMethod.Square,
            Notes = ImportTracking.SquareNote,
            ImportSource = ImportTracking.Square,
            OriginalCurrency = currency
        };
        UsdConversion.Apply(data, expense, UsdConversion.CachedRate(currency, date));
        data.Expenses.Add(expense);
        creation.Expenses.Add(expense);
    }

    /// <summary>The code of the highest Square tax the seller charges, which is the one most refunds give back.</summary>
    private ResolvedTaxCode? MainCode(CompanyData data, DateTime date) =>
        data.Settings.Integrations.Square.TaxCodes
            .OrderByDescending(t => t.Percentage)
            .Select(t => _catalog.Resolve(t.TaxCodeId, date))
            .FirstOrDefault(c => c is { Parts.Count: > 0 });

    private void AddFeeExpense(CompanyData data, SquareDay day, string currency, string reference, SquareImportCreation creation)
    {
        var date = day.Date;
        var fees = day.CardFees;
        var noTax = IntegrationTaxCodes.HomeNoTax(data, _catalog, _rules, date, creation.TaxCodes);
        // A day whose refunds gave back more fees than its sales cost is a credit below zero, which a line cannot hold.
        var lines = fees > 0
            ? new List<LineItem>
            {
                new()
                {
                    ProductId = ResolveFeesProduct(data, creation),
                    Description = FeesProductName,
                    Quantity = 1,
                    UnitPrice = fees,
                    TaxRate = 0,
                    TaxCodeId = noTax
                }
            }
            : [];

        var expense = new Expense
        {
            Id = new IdGenerator(data).NextExpenseId(date, _taken.Expenses),
            Date = date,
            Description = $"Square card fees, {day.LocationName}",
            SupplierId = ResolveSupplier(data, creation),
            LineItems = lines,
            Quantity = 1,
            UnitPrice = fees,
            Amount = fees,
            TaxAmount = 0,
            TaxRate = 0,
            TaxCodeId = noTax,
            Total = fees,
            ReferenceNumber = reference,
            PaymentMethod = PaymentMethod.Square,
            Notes = ImportTracking.SquareNote,
            ImportSource = ImportTracking.Square,
            OriginalCurrency = currency
        };
        UsdConversion.Apply(data, expense, UsdConversion.CachedRate(currency, date));
        data.Expenses.Add(expense);
        creation.Expenses.Add(expense);
    }

    private string ResolveCustomer(CompanyData data, SquareImportCreation creation)
    {
        if (_customerId != null) return _customerId;

        if (ImportLookup.FindCustomer(data, null, CustomerName) is { } existing) return _customerId = existing.Id;

        var customer = new Customer { Id = new IdGenerator(data).NextCustomerId(_taken.Customers), Name = CustomerName };
        data.Customers.Add(customer);
        creation.Entities.Add(customer);
        return _customerId = customer.Id;
    }

    private string ResolveSupplier(CompanyData data, SquareImportCreation creation)
    {
        if (_supplierId != null) return _supplierId;

        if (ImportLookup.FindSupplier(data, null, SupplierName) is { } existing) return _supplierId = existing.Id;

        var supplier = new Supplier { Id = new IdGenerator(data).NextSupplierId(_taken.Suppliers), Name = SupplierName };
        data.Suppliers.Add(supplier);
        creation.Entities.Add(supplier);
        return _supplierId = supplier.Id;
    }

    private string ResolveProduct(CompanyData data, string name, string itemType, SquareImportCreation creation) =>
        ImportLookup.FindProduct(data, name, CategoryType.Revenue)?.Id
        ?? NewProduct(data, name, CategoryType.Revenue, itemType, Kind.Sales, creation);

    private string ResolveTipsProduct(CompanyData data, SquareImportCreation creation) =>
        ImportLookup.FindProduct(data, TipsProductName, CategoryType.Revenue)?.Id
        ?? NewProduct(data, TipsProductName, CategoryType.Revenue, "Service", Kind.Tips, creation);

    private string ResolveFeesProduct(CompanyData data, SquareImportCreation creation) =>
        ImportLookup.FindProduct(data, FeesProductName, CategoryType.Expense)?.Id
        ?? NewProduct(data, FeesProductName, CategoryType.Expense, "Service", Kind.Fees, creation);

    private string NewProduct(CompanyData data, string name, CategoryType type, string itemType, Kind kind, SquareImportCreation creation)
    {
        var product = new Product
        {
            Id = new IdGenerator(data).NextProductId(_taken.Products),
            Name = name,
            CategoryId = ResolveCategory(data, kind, creation),
            Type = type,
            ItemType = itemType,
            TrackInventory = false
        };
        data.Products.Add(product);
        creation.Entities.Add(product);
        return product.Id;
    }

    /// <summary>The category chosen in Settings, or the default one found or made again when that was deleted.</summary>
    private string ResolveCategory(CompanyData data, Kind kind, SquareImportCreation creation)
    {
        if (_categoryIds.TryGetValue(kind, out var cached)) return cached;

        var square = data.Settings.Integrations.Square;
        var type = kind == Kind.Fees ? CategoryType.Expense : CategoryType.Revenue;
        var chosen = kind switch { Kind.Sales => square.SalesCategoryId, Kind.Tips => square.TipsCategoryId, _ => square.FeesCategoryId };
        if (chosen != null && data.Categories.FirstOrDefault(c => c.Id == chosen && c.Type == type) is { } existing)
            return _categoryIds[kind] = existing.Id;

        var category = ImportLookup.FindOrCreateCategory(data, type, DefaultCategoryName(kind), out var created);
        if (created) creation.Entities.Add(category);
        switch (kind)
        {
            case Kind.Sales: square.SalesCategoryId = category.Id; break;
            case Kind.Tips: square.TipsCategoryId = category.Id; break;
            default: square.FeesCategoryId = category.Id; break;
        }
        return _categoryIds[kind] = category.Id;
    }

    private static string DefaultCategoryName(Kind kind) => kind switch
    {
        Kind.Sales => SalesCategoryName,
        Kind.Tips => TipsCategoryName,
        _ => FeesCategoryName
    };

    /// <summary>Sets the sales, tips and card fee categories a newly connected account has none for, finding or making each.</summary>
    public static bool EnsureCategories(CompanyData data)
    {
        var square = data.Settings.Integrations.Square;
        var changed = false;
        string Ensure(string? current, CategoryType type, string name)
        {
            if (current != null && data.Categories.Any(c => c.Id == current && c.Type == type))
                return current;
            changed = true;
            return ImportLookup.FindOrCreateCategory(data, type, name, out _).Id;
        }

        square.SalesCategoryId = Ensure(square.SalesCategoryId, CategoryType.Revenue, SalesCategoryName);
        square.TipsCategoryId = Ensure(square.TipsCategoryId, CategoryType.Revenue, TipsCategoryName);
        square.FeesCategoryId = Ensure(square.FeesCategoryId, CategoryType.Expense, FeesCategoryName);
        return changed;
    }
}
