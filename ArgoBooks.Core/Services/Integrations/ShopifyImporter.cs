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

/// <summary>Writes Shopify orders as sales with their fees, refunds as returns and payouts for bank matching, listing what it took so the sync can claim it.</summary>
public class ShopifyImporter(SalesTaxRulesService? rules = null)
{
    public const string SalesCategoryName = "Shopify sales";
    public const string SupplierName = "Shopify";
    public const string FeeDescription = "Shopify Payments fee";
    public const string RefundNotePrefix = "Shopify refund ";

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

    private TakenIds _taken = null!;
    private string? _salesCategoryId;
    private string? _supplierId;

    public void Import(CompanyData data, ShopifySyncPreview preview, ShopifyImportCreation creation)
    {
        _taken = new TakenIds(data);
        _salesCategoryId = null;
        _supplierId = null;

        var catalog = new TaxCodeCatalog(data, _rules);
        var chooser = new TaxCodeChooser(data, catalog, _rules);
        var mapper = new ShopifyTaxMapper(data, catalog, chooser, _rules);

        foreach (var order in preview.Orders) ImportOrder(data, order, mapper, catalog, chooser, creation);
        foreach (var refund in preview.Refunds) ImportRefund(data, refund, creation);
        foreach (var payout in preview.Payouts) ImportPayout(data, payout, creation);

        if (creation.AnyCreated) data.MarkAsModified();
    }

    /// <summary>The sale a Shopify sync made for the order, by its gid, or by its name, such as #1001, on a Shopify sale that has no gid stored.</summary>
    public static Revenue? RevenueFor(CompanyData data, string orderId, string orderName) =>
        data.Revenues.FirstOrDefault(r => r.ShopifyOrderId == orderId)
        ?? data.Revenues.FirstOrDefault(r => r.ShopifyOrderId == null && r.ReferenceNumber == orderName
                                             && (r.ImportSource == ImportTracking.Shopify || r.Notes == ImportTracking.ShopifyNote));

    /// <summary>The Shopify Payments fee expense a Shopify sync made for the order, by its name, such as #1003, and the day it was processed.</summary>
    private static Expense? FeeFor(CompanyData data, string orderName, DateTime date) =>
        data.Expenses.FirstOrDefault(e => e.ImportSource == ImportTracking.Shopify && e.Description == FeeDescription
                                          && e.ReferenceNumber == orderName && e.Date.Date == date.Date);

    /// <summary>Shopify's yyyy-MM-dd in the store's time zone, or today when the server sent something else.</summary>
    internal static DateTime ParseDate(string? value) =>
        DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : DateTime.Today;

    private void ImportOrder(
        CompanyData data, ShopifyOrder order, ShopifyTaxMapper mapper, TaxCodeCatalog catalog, TaxCodeChooser chooser,
        ShopifyImportCreation creation)
    {
        creation.ClaimedOrderIds.Add(order.Id);
        if (RevenueFor(data, order.Id, order.Name) != null)
        {
            creation.SkippedOrderIds.Add(order.Id);
            return;
        }

        var currency = ImportLookup.NormalizeCurrency(order.Currency);
        decimal Money(long minor) => ArgoMoney.ToDecimal(minor, currency);
        var date = ParseDate(order.ProcessedOn);

        // A gift card becomes income on the order that spends it, so the sale leaves out the cards it sold, and an order of only gift cards keeps just the fee on its payment.
        if (order.WithoutGiftCards() is not { } sold)
        {
            // Such an order makes no sale to find it by, so its fee expense is what shows it is already in the books.
            if (FeeFor(data, order.Name, date) != null || !ImportFees(data, order, date, currency, catalog, chooser, creation))
                creation.SkippedOrderIds.Add(order.Id);
            return;
        }
        order = sold;

        var customerId = ResolveCustomer(data, order.CustomerName, creation);

        var tax = mapper.Map(order, date, customerId);
        creation.TaxCodes.AddRange(tax.NewCodes);

        var lines = order.Lines.Select((line, i) => new LineItem
        {
            ProductId = ResolveProduct(data, line, currency, creation),
            Description = ProductName(line),
            Quantity = line.Quantity,
            UnitPrice = Money(line.UnitPrice),
            Discount = Money(line.Discount),
            TaxCodeId = i < tax.LineCodeIds.Count ? tax.LineCodeIds[i] : null,
            TaxRate = LineTaxRate(line)
        }).ToList();

        // Prices that include tax keep it inside the subtotal and the total adds none on top, as docs/Calculations.md §4 has it.
        var subtotal = Money(order.Subtotal);
        var taxAmount = Money(order.Tax);
        var shipping = Money(order.Shipping);
        // Lines carry their own share of the order's discounts, so only the part on shipping is left for the sale itself.
        var shippingDiscount = Money(Math.Max(0, order.Discount - order.Lines.Sum(l => l.Discount)));
        var taxable = order.TaxesIncluded ? subtotal + shipping - shippingDiscount - taxAmount : subtotal + shipping - shippingDiscount;
        var quantity = order.Lines.Sum(l => (decimal)l.Quantity);

        var revenue = new Revenue
        {
            Id = new IdGenerator(data).NextRevenueId(date, _taken.Revenues),
            Date = date,
            Description = $"Shopify order {order.Name}",
            CustomerId = customerId ?? string.Empty,
            LineItems = lines,
            Quantity = quantity > 0 ? quantity : 1,
            UnitPrice = quantity > 0 ? Math.Round(subtotal / quantity, 2, MidpointRounding.AwayFromZero) : subtotal,
            Amount = subtotal,
            Subtotal = subtotal,
            Discount = shippingDiscount,
            ShippingCost = shipping,
            TaxAmount = taxAmount,
            TaxRate = taxable > 0 ? taxAmount / taxable * 100m : 0m,
            TaxCodeId = tax.CodeId,
            TaxParts = tax.Parts,
            SupplyPlace = new SupplyPlace { Country = tax.Place.Country, Region = tax.Place.Region },
            PricesIncludeTax = order.TaxesIncluded,
            Total = Money(order.Total),
            ReferenceNumber = order.Name,
            ShopifyOrderId = order.Id,
            Notes = ImportTracking.ShopifyNote,
            ImportSource = ImportTracking.Shopify,
            OriginalCurrency = currency,
            PaymentStatus = RevenuePaymentStatus.Paid
        };
        UsdConversion.Apply(data, revenue, UsdConversion.CachedRate(currency, date));
        data.Revenues.Add(revenue);
        creation.Revenues.Add(revenue);

        ImportFees(data, order, date, currency, catalog, chooser, creation);
    }

    /// <summary>The line's tax as a fraction of its own subtotal, so the line item's tax is what Shopify charged whether or not its price holds the tax.</summary>
    private static decimal LineTaxRate(ShopifyLine line)
    {
        long subtotal = line.UnitPrice * line.Quantity - line.Discount;
        long tax = (line.TaxLines ?? []).Sum(t => t.Amount);
        return subtotal > 0 ? (decimal)tax / subtotal : 0m;
    }

    /// <summary>The product title with its variant, such as "T-shirt - M", since each variant is its own product.</summary>
    private static string ProductName(ShopifyLine line) =>
        string.IsNullOrWhiteSpace(line.VariantTitle) || line.VariantTitle == "Default Title"
            ? line.Title
            : $"{line.Title} - {line.VariantTitle.Trim()}";

    /// <summary>Records the order's Shopify Payments fees as one expense, and says whether there were any.</summary>
    private bool ImportFees(
        CompanyData data, ShopifyOrder order, DateTime date, string currency, TaxCodeCatalog catalog, TaxCodeChooser chooser,
        ShopifyImportCreation creation)
    {
        var fees = order.Fees ?? [];
        var amount = ArgoMoney.ToDecimal(fees.Sum(f => f.Amount), currency);
        var tax = ArgoMoney.ToDecimal(fees.Sum(f => f.Tax), currency);
        if (amount <= 0 && tax <= 0) return false;

        var supplierId = ResolveSupplier(data, creation);
        var choice = chooser.ForPurchase(new PurchaseContext(date, supplierId, null, null, IsService: true));
        var chosen = catalog.Resolve(choice.CodeId, date);
        var (codeId, parts) = ScannedTaxMatcher.Match([], [], chosen, tax, amount, _rules);
        if (ImportedTax.NoTaxCodeFor(new ImportTaxContext(data, catalog, chooser, _rules, creation.TaxCodes), chosen, tax, date) is { } noTax)
        {
            codeId = noTax;
            parts = [];
        }

        // Shopify lists a fee's amount and its tax apart, so the expense's total is the two together.
        var expense = new Expense
        {
            Id = new IdGenerator(data).NextExpenseId(date, _taken.Expenses),
            Date = date,
            Description = FeeDescription,
            SupplierId = supplierId,
            Quantity = 1,
            UnitPrice = amount,
            Amount = amount,
            TaxAmount = tax,
            TaxRate = amount > 0 ? tax / amount * 100m : 0m,
            TaxCodeId = codeId,
            TaxParts = parts,
            Total = amount + tax,
            ReferenceNumber = order.Name,
            Notes = ImportTracking.ShopifyNote,
            ImportSource = ImportTracking.Shopify,
            OriginalCurrency = currency
        };
        UsdConversion.Apply(data, expense, UsdConversion.CachedRate(currency, date));
        data.Expenses.Add(expense);
        creation.Expenses.Add(expense);
        return true;
    }

    private void ImportRefund(CompanyData data, ShopifyRefund refund, ShopifyImportCreation creation)
    {
        var note = RefundNotePrefix + refund.Id;
        if (data.Returns.Any(r => r.Notes == note))
        {
            creation.ClaimedRefundIds.Add(refund.Id);
            return;
        }

        // The server sends a refund without its order only once the order is imported, so a missing sale was deleted and the refund is claimed to stop it coming back.
        if (RevenueFor(data, refund.OrderId, refund.OrderName) is not { } revenue)
        {
            creation.ClaimedRefundIds.Add(refund.Id);
            return;
        }

        var currency = ImportLookup.NormalizeCurrency(refund.Currency, revenue.OriginalCurrency);
        var ret = new Return
        {
            Id = new IdGenerator(data).NextReturnId(_taken.Returns),
            OriginalTransactionId = revenue.Id,
            ReturnType = "Customer",
            CustomerId = revenue.CustomerId ?? string.Empty,
            ReturnDate = ParseDate(refund.CreatedOn),
            RefundAmount = ArgoMoney.ToDecimal(refund.Amount, currency),
            RefundTax = ArgoMoney.ToDecimal(refund.Tax, currency),
            Status = ReturnStatus.Completed,
            Notes = note
        };

        // A refund that brings the sale's refunds up to its total takes back every line and the shipping, so the sale reads as returned in full.
        var refundedBefore = data.Returns
            .Where(r => r.OriginalTransactionId == revenue.Id && r.Status != ReturnStatus.Rejected)
            .Sum(r => r.RefundAmount);
        if (refundedBefore + ret.RefundAmount >= revenue.Total)
        {
            ret.Items = TransactionReturns.LinesOf(data, revenue)
                .Where(l => l.Remaining > 0)
                .Select(l => new ReturnItem { ProductId = l.Item.ProductId ?? "", Quantity = l.Remaining, LineIndex = l.Index })
                .ToList();
            ret.IncludesShipping = revenue.ShippingCost > 0;
        }
        data.Returns.Add(ret);
        ReturnRefunds.Record(data, ret);
        creation.Returns.Add(ret);
        creation.ClaimedRefundIds.Add(refund.Id);
    }

    private static void ImportPayout(CompanyData data, ShopifyPayout payout, ShopifyImportCreation creation)
    {
        creation.ClaimedPayoutIds.Add(payout.Id);
        var shopify = data.Settings.Integrations.Shopify;
        if (shopify.ImportedPayouts.Any(p => p.PayoutId == payout.Id)) return;

        var record = new ShopifyPayoutRecord
        {
            PayoutId = payout.Id,
            AmountCents = Math.Abs(payout.Net),
            Currency = ImportLookup.NormalizeCurrency(payout.Currency, shopify.ShopCurrency ?? "USD"),
            Date = ParseDate(payout.IssuedOn)
        };
        shopify.ImportedPayouts.Add(record);
        creation.Payouts.Add(record);
    }

    private string? ResolveCustomer(CompanyData data, string? name, ShopifyImportCreation creation)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        name = name.Trim();

        if (ImportLookup.FindCustomer(data, null, name) is { } existing) return existing.Id;

        var customer = new Customer { Id = new IdGenerator(data).NextCustomerId(_taken.Customers), Name = name };
        data.Customers.Add(customer);
        creation.Entities.Add(customer);
        return customer.Id;
    }

    private string ResolveSupplier(CompanyData data, ShopifyImportCreation creation)
    {
        if (_supplierId != null) return _supplierId;

        if (ImportLookup.FindSupplier(data, null, SupplierName) is { } existing) return _supplierId = existing.Id;

        var supplier = new Supplier { Id = new IdGenerator(data).NextSupplierId(_taken.Suppliers), Name = SupplierName };
        data.Suppliers.Add(supplier);
        creation.Entities.Add(supplier);
        return _supplierId = supplier.Id;
    }

    /// <summary>The product the line sold, by SKU and then by title with its variant, or a new one under "Shopify sales".</summary>
    private string ResolveProduct(CompanyData data, ShopifyLine line, string currency, ShopifyImportCreation creation)
    {
        var sku = line.Sku?.Trim();
        if (!string.IsNullOrEmpty(sku)
            && data.Products.FirstOrDefault(p => string.Equals(p.Sku, sku, StringComparison.OrdinalIgnoreCase)) is { } bySku)
            return bySku.Id;

        var name = ProductName(line);
        if (ImportLookup.FindProduct(data, name, CategoryType.Revenue) is { } byName) return byName.Id;

        var product = new Product
        {
            Id = new IdGenerator(data).NextProductId(_taken.Products),
            Name = name,
            Sku = sku ?? string.Empty,
            CategoryId = ResolveSalesCategory(data, creation),
            Type = CategoryType.Revenue,
            ItemType = "Product"
        };

        // A product's price is in the company's currency, so one sold in another currency is left without a price rather than given a wrong one.
        if (currency == ImportLookup.NormalizeCurrency(data.Settings.Localization.Currency))
            product.UnitPrice = ArgoMoney.ToDecimal(line.UnitPrice, currency);

        data.Products.Add(product);
        creation.Entities.Add(product);
        return product.Id;
    }

    private string ResolveSalesCategory(CompanyData data, ShopifyImportCreation creation)
    {
        if (_salesCategoryId != null) return _salesCategoryId;

        var category = ImportLookup.FindOrCreateCategory(data, CategoryType.Revenue, SalesCategoryName, out var created);
        if (created) creation.Entities.Add(category);
        return _salesCategoryId = category.Id;
    }
}
