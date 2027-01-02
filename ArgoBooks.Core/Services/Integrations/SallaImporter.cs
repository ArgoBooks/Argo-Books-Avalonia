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

/// <summary>Everything one Salla import created and claimed, so it undoes and redoes as one step and an undo hands the claim back.</summary>
public class SallaImportCreation : IntegrationImportCreation
{
    public List<SallaBalanceEntry> Balance { get; } = [];
    public List<TaxCode> TaxCodes { get; } = [];
    public List<string> ClaimedOrderIds { get; } = [];
    public List<string> ClaimedRefundIds { get; } = [];
    public string? BatchId { get; set; }

    public bool AnyClaimed => ClaimedOrderIds.Count > 0 || ClaimedRefundIds.Count > 0;

    public override bool AnyCreated => base.AnyCreated || Balance.Count > 0 || TaxCodes.Count > 0;

    protected override void UndoIntegrationState(CompanyData data)
    {
        var salla = data.Settings.Integrations.Salla;
        IntegrationTaxCodes.RemoveUnused(data, TaxCodes);
        foreach (var entry in Balance) salla.Balance.Remove(entry);
        if (BatchId != null) salla.ImportedBatches.Remove(BatchId);
        salla.LastSyncTime = PreviousSyncTime;
    }

    protected override void RedoIntegrationState(CompanyData data)
    {
        var salla = data.Settings.Integrations.Salla;
        foreach (var code in TaxCodes) if (!data.TaxCodes.Contains(code)) data.TaxCodes.Add(code);
        foreach (var entry in Balance) if (!salla.Balance.Contains(entry)) salla.Balance.Add(entry);
        if (BatchId != null && !salla.ImportedBatches.Contains(BatchId)) salla.ImportedBatches.Add(BatchId);
        salla.LastSyncTime = NewSyncTime;
    }
}

/// <summary>
/// Writes Salla orders as paid sales carrying the number and UUID of the ZATCA invoice Salla issued, the Salla Payments fee on each as an
/// expense with its VAT, refunds as returns linked to their sales, and what each online order leaves in the Salla balance for payout matching.
/// </summary>
public class SallaImporter(SalesTaxRulesService? rules = null)
{
    public const string SalesCategoryName = "Salla sales";
    public const string SupplierName = "Salla";
    public const string FeeDescription = "Salla Payments fee";
    public const string RefundNotePrefix = "Salla refund ";

    private readonly SalesTaxRulesService _rules = rules ?? SalesTaxRulesService.Shared;
    private HashSet<string> _customers = [], _suppliers = [], _products = [], _expenses = [], _revenues = [], _returns = [];
    private string? _categoryId, _supplierId;

    public void Import(CompanyData data, IReadOnlyList<SallaOrder> orders, IReadOnlyList<SallaRefund> refunds, SallaImportCreation creation)
    {
        _customers = IdGenerator.TakenSet(data.Customers.Select(c => c.Id));
        _suppliers = IdGenerator.TakenSet(data.Suppliers.Select(s => s.Id));
        _products = IdGenerator.TakenSet(data.Products.Select(p => p.Id));
        _expenses = IdGenerator.TakenSet(data.Expenses.Select(e => e.Id));
        _revenues = IdGenerator.TakenSet(data.Revenues.Select(r => r.Id));
        _returns = IdGenerator.TakenSet(data.Returns.Select(r => r.Id));
        _categoryId = null;
        _supplierId = null;

        var catalog = new TaxCodeCatalog(data, _rules);
        var chooser = new TaxCodeChooser(data, catalog, _rules);
        foreach (var order in orders) ImportOrder(data, order, catalog, chooser, creation);
        foreach (var refund in refunds) ImportRefund(data, refund, creation);
        if (creation.AnyCreated) data.MarkAsModified();
    }

    public static Revenue? RevenueFor(CompanyData data, string orderId) => data.Revenues.FirstOrDefault(r => r.SallaOrderId == orderId);

    /// <summary>The day of a Salla date, which the server sends in the store's own time.</summary>
    internal static DateTime ParseDate(string? value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.Date : DateTime.Today;

    /// <summary>Whether the store's prices hold the VAT, which Salla leaves to the store's settings, read from whether the total adds the VAT on top.</summary>
    internal static bool TaxIncluded(SallaOrder order)
    {
        var charged = order.SubTotal + order.Shipping - order.Discount;
        return Math.Abs(charged - order.Total) < Math.Abs(charged + order.Tax - order.Total);
    }

    private void ImportOrder(CompanyData data, SallaOrder order, TaxCodeCatalog catalog, TaxCodeChooser chooser, SallaImportCreation creation)
    {
        creation.ClaimedOrderIds.Add(order.Id);
        if (RevenueFor(data, order.Id) != null)
            return;

        var currency = ImportLookup.NormalizeCurrency(order.Currency);
        decimal Money(long minor) => ArgoMoney.ToDecimal(minor, currency);
        var date = ParseDate(order.Date);
        var customerId = ResolveCustomer(data, order.CustomerName, creation);
        var subtotal = Money(order.SubTotal);
        var shipping = Money(order.Shipping);
        var discount = Money(order.Discount);
        var tax = Money(order.Tax);
        var included = TaxIncluded(order);
        var charged = subtotal + shipping - discount;
        var taxable = included ? charged - tax : charged;

        var choice = chooser.ForSale(new SaleContext(date, customerId, null, IsService: false, AmountBeforeTax: taxable));
        var (codeId, parts) = TaxFor(data, catalog, chooser, choice.CodeId, tax, taxable, date, creation);
        var rate = charged > 0 ? tax / charged : 0m;

        var lines = order.Lines.Select(line => new LineItem
        {
            ProductId = ResolveProduct(data, line, currency, creation),
            Description = line.Name,
            Quantity = line.Quantity,
            UnitPrice = Money(line.UnitPrice),
            TaxCodeId = codeId,
            TaxRate = rate
        }).ToList();
        var quantity = order.Lines.Sum(l => (decimal)l.Quantity);

        var revenue = new Revenue
        {
            Id = new IdGenerator(data).NextRevenueId(date, _revenues),
            Date = date,
            Description = $"Salla order #{order.ReferenceId}",
            CustomerId = customerId ?? string.Empty,
            LineItems = lines,
            Quantity = quantity > 0 ? quantity : 1,
            UnitPrice = quantity > 0 ? Math.Round(subtotal / quantity, 2, MidpointRounding.AwayFromZero) : subtotal,
            Amount = subtotal,
            Subtotal = subtotal,
            Discount = discount,
            ShippingCost = shipping,
            TaxAmount = tax,
            TaxRate = taxable > 0 ? tax / taxable * 100m : 0m,
            TaxCodeId = codeId,
            TaxParts = parts,
            SupplyPlace = new SupplyPlace { Country = choice.Place.Country, Region = choice.Place.Region },
            PricesIncludeTax = included,
            Total = Money(order.Total),
            ReferenceNumber = "#" + order.ReferenceId,
            SallaOrderId = order.Id,
            SallaInvoiceNumber = string.IsNullOrWhiteSpace(order.InvoiceNumber) ? null : order.InvoiceNumber.Trim(),
            SallaInvoiceUuid = string.IsNullOrWhiteSpace(order.InvoiceUuid) ? null : order.InvoiceUuid.Trim(),
            Notes = string.IsNullOrWhiteSpace(order.InvoiceNumber) ? ImportTracking.SallaNote : $"{ImportTracking.SallaNote} · ZATCA invoice {order.InvoiceNumber!.Trim()}",
            ImportSource = ImportTracking.Salla,
            OriginalCurrency = currency,
            PaymentStatus = RevenuePaymentStatus.Paid
        };
        UsdConversion.Apply(data, revenue, UsdConversion.CachedRate(currency, date));
        data.Revenues.Add(revenue);
        creation.Revenues.Add(revenue);

        if (SallaFees.For(order.PaymentMethod, order.CardScheme, revenue.Total) is { } fee)
        {
            ImportFee(data, order, fee, date, currency, catalog, chooser, creation);
            var entry = new SallaBalanceEntry
            {
                OrderId = order.Id, Date = date,
                Net = ArgoMoney.ToMinorUnits(revenue.Total - fee.Total, currency)
            };
            data.Settings.Integrations.Salla.Balance.Add(entry);
            creation.Balance.Add(entry);
        }
    }

    private (string? CodeId, List<RecordedTaxPart> Parts) TaxFor(CompanyData data, TaxCodeCatalog catalog, TaxCodeChooser chooser, string? choice,
        decimal tax, decimal amount, DateTime date, SallaImportCreation creation)
    {
        var chosen = catalog.Resolve(choice, date);
        var (codeId, parts) = ScannedTaxMatcher.Match([], [], chosen, tax, amount, _rules);
        if (ImportedTax.NoTaxCodeFor(new ImportTaxContext(data, catalog, chooser, _rules, creation.TaxCodes), chosen, tax, date) is { } noTax)
            return (noTax, []);
        return (codeId, parts);
    }

    private void ImportFee(CompanyData data, SallaOrder order, SallaFee fee, DateTime date, string currency, TaxCodeCatalog catalog,
        TaxCodeChooser chooser, SallaImportCreation creation)
    {
        var supplierId = ResolveSupplier(data, creation);
        var choice = chooser.ForPurchase(new PurchaseContext(date, supplierId, null, null, IsService: true));
        var (codeId, parts) = TaxFor(data, catalog, chooser, choice.CodeId, fee.Vat, fee.Fee, date, creation);
        var expense = new Expense
        {
            Id = new IdGenerator(data).NextExpenseId(date, _expenses),
            Date = date,
            Description = FeeDescription,
            SupplierId = supplierId,
            Quantity = 1,
            UnitPrice = fee.Fee,
            Amount = fee.Fee,
            TaxAmount = fee.Vat,
            TaxRate = fee.Fee > 0 ? fee.Vat / fee.Fee * 100m : 0m,
            TaxCodeId = codeId,
            TaxParts = parts,
            Total = fee.Total,
            ReferenceNumber = "#" + order.ReferenceId,
            Notes = ImportTracking.SallaNote,
            ImportSource = ImportTracking.Salla,
            OriginalCurrency = currency
        };
        UsdConversion.Apply(data, expense, UsdConversion.CachedRate(currency, date));
        data.Expenses.Add(expense);
        creation.Expenses.Add(expense);
    }

    private void ImportRefund(CompanyData data, SallaRefund refund, SallaImportCreation creation)
    {
        creation.ClaimedRefundIds.Add(refund.Id);
        var note = RefundNotePrefix + refund.Id;
        // A refund whose sale was deleted is claimed all the same, so it doesn't come back on every sync.
        if (data.Returns.Any(r => r.Notes == note || r.Notes?.StartsWith(note + " · ", StringComparison.Ordinal) == true)
            || RevenueFor(data, refund.OrderId) is not { } revenue)
            return;

        var ret = new Return
        {
            Id = new IdGenerator(data).NextReturnId(_returns),
            OriginalTransactionId = revenue.Id,
            ReturnType = "Customer",
            CustomerId = revenue.CustomerId ?? string.Empty,
            ReturnDate = ParseDate(refund.Date),
            RefundAmount = ArgoMoney.ToDecimal(refund.Amount, "SAR"),
            RefundTax = ArgoMoney.ToDecimal(refund.Tax, "SAR"),
            Status = ReturnStatus.Completed,
            Notes = string.IsNullOrWhiteSpace(refund.CreditNoteNumber) ? note : $"{note} · ZATCA credit note {refund.CreditNoteNumber.Trim()}"
        };
        var refundedBefore = data.Returns.Where(r => r.OriginalTransactionId == revenue.Id && r.Status != ReturnStatus.Rejected).Sum(r => r.RefundAmount);
        if (refundedBefore + ret.RefundAmount >= revenue.Total)
        {
            ret.Items = TransactionReturns.LinesOf(data, revenue).Where(l => l.Remaining > 0)
                .Select(l => new ReturnItem { ProductId = l.Item.ProductId ?? "", Quantity = l.Remaining, LineIndex = l.Index }).ToList();
            ret.IncludesShipping = revenue.ShippingCost > 0;
        }
        data.Returns.Add(ret);
        ReturnRefunds.Record(data, ret);
        creation.Returns.Add(ret);

        // Salla pays an online order's refund out of the balance, so the next payout carries that much less.
        var balance = data.Settings.Integrations.Salla.Balance;
        if (balance.Any(e => e.OrderId == refund.OrderId && e.Net > 0))
        {
            var entry = new SallaBalanceEntry { OrderId = refund.OrderId, Date = ret.ReturnDate, Net = -refund.Amount };
            balance.Add(entry);
            creation.Balance.Add(entry);
        }
    }

    private string? ResolveCustomer(CompanyData data, string? name, SallaImportCreation creation)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        name = name.Trim();
        if (ImportLookup.FindCustomer(data, null, name) is { } existing) return existing.Id;
        var customer = new Customer { Id = new IdGenerator(data).NextCustomerId(_customers), Name = name };
        data.Customers.Add(customer);
        creation.Entities.Add(customer);
        return customer.Id;
    }

    private string ResolveSupplier(CompanyData data, SallaImportCreation creation)
    {
        if (_supplierId != null) return _supplierId;
        if (ImportLookup.FindSupplier(data, null, SupplierName) is { } existing) return _supplierId = existing.Id;
        var supplier = new Supplier { Id = new IdGenerator(data).NextSupplierId(_suppliers), Name = SupplierName };
        data.Suppliers.Add(supplier);
        creation.Entities.Add(supplier);
        return _supplierId = supplier.Id;
    }

    private string ResolveProduct(CompanyData data, SallaLine line, string currency, SallaImportCreation creation)
    {
        var sku = line.Sku?.Trim();
        if (!string.IsNullOrEmpty(sku) && data.Products.FirstOrDefault(p => string.Equals(p.Sku, sku, StringComparison.OrdinalIgnoreCase)) is { } bySku)
            return bySku.Id;
        if (ImportLookup.FindProduct(data, line.Name, CategoryType.Revenue) is { } byName) return byName.Id;

        _categoryId ??= ResolveCategory(data, creation);
        var product = new Product
        {
            Id = new IdGenerator(data).NextProductId(_products),
            Name = line.Name,
            Sku = sku ?? string.Empty,
            CategoryId = _categoryId,
            Type = CategoryType.Revenue,
            ItemType = "Product"
        };
        if (currency == ImportLookup.NormalizeCurrency(data.Settings.Localization.Currency))
            product.UnitPrice = ArgoMoney.ToDecimal(line.UnitPrice, currency);
        data.Products.Add(product);
        creation.Entities.Add(product);
        return product.Id;
    }

    private static string ResolveCategory(CompanyData data, SallaImportCreation creation)
    {
        var category = ImportLookup.FindOrCreateCategory(data, CategoryType.Revenue, SalesCategoryName, out var created);
        if (created) creation.Entities.Add(category);
        return category.Id;
    }
}

/// <summary>Reads what a connected Salla store has waiting through argorobots.com, imports it, and claims it there so it isn't offered again.</summary>
public class SallaSyncService(SallaApiClient client, SalesTaxRulesService? rules = null)
{
    private const int MaxPages = 100;

    /// <summary>Every order and refund waiting, with those already in the books left out.</summary>
    public async Task<SallaPendingPage> PreviewAsync(CompanyData data, CancellationToken ct = default)
    {
        var salla = data.Settings.Integrations.Salla;
        if (!salla.Connected || string.IsNullOrWhiteSpace(salla.ConnectionToken))
            return new SallaPendingPage([], [], null, false, null);
        foreach (var batchId in salla.UnreleasedBatches.ToList())
            await TryReleaseBatchAsync(data, batchId, ct);
        foreach (var key in salla.UnansweredClaims.ToList())
        {
            try
            {
                await client.ReleaseClaimAsync(salla.ConnectionToken, key, ct);
                salla.UnansweredClaims.Remove(key);
            }
            catch (SallaApiException ex) when (ex.Code == "NOT_FOUND")
            {
                salla.UnansweredClaims.Remove(key);
            }
        }

        var orders = new List<SallaOrder>();
        var refunds = new List<SallaRefund>();
        SallaCounts? counts = null;
        string? cursor = null;
        for (var page = 0; page < MaxPages; page++)
        {
            var answer = await client.PageAsync(salla.ConnectionToken, cursor, ct);
            orders.AddRange(answer.Orders ?? []);
            refunds.AddRange(answer.Refunds ?? []);
            counts ??= answer.Counts;
            if (!answer.HasMore || string.IsNullOrEmpty(answer.NextCursor)) break;
            cursor = answer.NextCursor;
        }
        return new SallaPendingPage(
            orders.DistinctBy(o => o.Id).ToList(),
            refunds.DistinctBy(r => r.Id).ToList(),
            counts, false, null);
    }

    /// <summary>The page without the orders and refunds dated in a filed VAT return, and how many were left out.</summary>
    public static SallaPendingPage WithoutFiledPeriods(CompanyData data, SallaPendingPage page, out int leftOut)
    {
        bool Open(string day) => !FiledPeriodLock.IsLocked(data, SallaImporter.ParseDate(day));

        var orders = page.Orders.Where(o => Open(o.Date)).ToList();
        var dropped = page.Orders.Except(orders).Select(o => o.Id).ToHashSet(StringComparer.Ordinal);
        // A refund of an order left out comes back with that order, so it is not counted on its own.
        var withOrder = page.Refunds.Where(r => !dropped.Contains(r.OrderId)).ToList();
        var refunds = withOrder.Where(r => Open(r.Date)).ToList();
        leftOut = page.Orders.Count - orders.Count + withOrder.Count - refunds.Count;
        return orders.Count == page.Orders.Count && refunds.Count == page.Refunds.Count ? page : page with { Orders = orders, Refunds = refunds };
    }

    /// <summary>Each order's total, in its own currency, on its day, for fetching the rates before the preview shows.</summary>
    public static IEnumerable<IncomingAmount> Amounts(SallaPendingPage page) =>
        page.Orders.Select(o => new IncomingAmount(ArgoMoney.ToDecimal(o.Total, o.Currency), ImportLookup.NormalizeCurrency(o.Currency), SallaImporter.ParseDate(o.Date)));

    /// <summary>Imports the page and claims it; a refused claim rolls the books back and rethrows.</summary>
    public async Task<SallaImportCreation> ImportAsync(CompanyData data, SallaPendingPage page, IProgress<int>? rateProgress = null, CancellationToken ct = default)
    {
        var salla = data.Settings.Integrations.Salla;
        var creation = new SallaImportCreation { PreviousSyncTime = salla.LastSyncTime, Pre = data.IdCounters.Clone() };
        if (page.Orders.Count + page.Refunds.Count == 0 || string.IsNullOrWhiteSpace(salla.ConnectionToken))
        {
            creation.Post = creation.Pre;
            return creation;
        }

        await IntegrationRates.EnsureAsync(Amounts(page), data.Settings.Localization.Currency, rateProgress, ct: ct);

        try
        {
            new SallaImporter(rules).Import(data, page.Orders, page.Refunds, creation);
            creation.ApplyStock(data);
        }
        catch
        {
            creation.Post = data.IdCounters.Clone();
            creation.Undo(data);
            throw;
        }
        creation.Post = data.IdCounters.Clone();

        if (creation.AnyClaimed)
        {
            var key = Guid.NewGuid().ToString("N");
            try
            {
                creation.BatchId = await ClaimAsync(salla.ConnectionToken, creation, key, ct);
            }
            catch (Exception ex)
            {
                creation.Undo(data);
                if (ex is not SallaApiException)
                    salla.UnansweredClaims.Add(key);
                throw;
            }
        }
        if (creation.BatchId != null && !salla.ImportedBatches.Contains(creation.BatchId))
            salla.ImportedBatches.Add(creation.BatchId);
        salla.LastSyncTime = DateTime.Now;
        creation.NewSyncTime = salla.LastSyncTime;
        data.MarkAsModified();
        return creation;
    }

    /// <summary>Claims under the key, asking once more under the same key when the answer is lost so the server replays its batch.</summary>
    private async Task<string> ClaimAsync(string token, SallaImportCreation creation, string key, CancellationToken ct)
    {
        try
        {
            return await client.ClaimAsync(token, creation.ClaimedOrderIds, creation.ClaimedRefundIds, key, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return await client.ClaimAsync(token, creation.ClaimedOrderIds, creation.ClaimedRefundIds, key, ct);
        }
    }

    /// <summary>Hands an undone import's batch back; one the server can't take now waits for the next sync.</summary>
    public async Task<bool> TryReleaseBatchAsync(CompanyData data, string batchId, CancellationToken ct = default)
    {
        var salla = data.Settings.Integrations.Salla;
        try
        {
            if (string.IsNullOrWhiteSpace(salla.ConnectionToken))
                throw new SallaApiException("DISCONNECTED", "Not connected.");
            await client.ReleaseAsync(salla.ConnectionToken, batchId, ct);
            salla.UnreleasedBatches.Remove(batchId);
            return true;
        }
        catch (Exception ex) when (ex is SallaApiException { Code: not "NOT_FOUND" } or HttpRequestException or TaskCanceledException)
        {
            if (!salla.UnreleasedBatches.Contains(batchId)) salla.UnreleasedBatches.Add(batchId);
            return false;
        }
        catch (SallaApiException)
        {
            salla.UnreleasedBatches.Remove(batchId);
            return false;
        }
    }

    /// <summary>Tells argorobots.com the company is letting the store go, when it can be reached.</summary>
    public async Task DisconnectAsync(CompanyData data, CancellationToken ct = default)
    {
        var token = data.Settings.Integrations.Salla.ConnectionToken;
        if (string.IsNullOrWhiteSpace(token))
            return;
        try
        {
            await client.DisconnectAsync(token, ct);
        }
        catch (Exception ex) when (ex is SallaApiException or HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            // The token is forgotten either way, and the server ends a connection that is replaced or removed on its own.
        }
    }

    /// <summary>Claims a redone import's orders and refunds again, under a new batch.</summary>
    public async Task<bool> TryReclaimAsync(CompanyData data, SallaImportCreation creation, CancellationToken ct = default)
    {
        var salla = data.Settings.Integrations.Salla;
        if (string.IsNullOrWhiteSpace(salla.ConnectionToken) || !creation.AnyClaimed)
            return false;
        var old = creation.BatchId;
        creation.BatchId = await client.ClaimAsync(salla.ConnectionToken, creation.ClaimedOrderIds, creation.ClaimedRefundIds, Guid.NewGuid().ToString("N"), ct);
        if (old != null) salla.ImportedBatches.Remove(old);
        if (!salla.ImportedBatches.Contains(creation.BatchId)) salla.ImportedBatches.Add(creation.BatchId);
        return true;
    }
}
