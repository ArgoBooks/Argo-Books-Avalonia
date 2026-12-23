using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Mileage;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.Sync;

/// <summary>
/// Turns a decrypted phone-scanned <see cref="CapturedTransaction"/> into an
/// <c>Expense</c>/<c>Revenue</c> + <c>Receipt</c> pair in <see cref="CompanyData"/>, replicating the
/// same construction path <c>ReceiptsModalsViewModel.CreateExpenseTransaction</c> /
/// <c>CreateRevenueTransaction</c> use for a desktop-scanned receipt, with <c>Receipt.Source</c> set to
/// <c>"Mobile"</c> instead of <c>"AI Scanned"</c>.
///
/// This is a plain Core service: unlike the ViewModel, it does not record an undo/redo action (that's a
/// UI-only concern tied to <c>App.UndoRedoManager</c>) and it does not call
/// <c>ReceiptsModalsViewModel.ApplyDisplayCurrency</c> (that reads <c>ArgoBooks.Services.CurrencyService
/// .CurrentCurrencyCode</c>, a UI-project static Core cannot reference). Amounts are stamped with the
/// company's default currency (<c>data.Settings.Localization.Currency</c>), matching the same
/// <c>OriginalCurrency</c> stamping <see cref="BankLineImportService"/> does for its own Core-only
/// transaction creation path, and given their USD base (or marked pending and queued) through
/// <see cref="UsdConversion"/>.
/// </summary>
public static class CaptureIngestService
{
    /// <summary>Bound on <c>CompanyData.IngestedScanUids</c>; oldest entries are trimmed past this.</summary>
    private const int MaxTrackedScanUids = 1000;

    /// <summary>
    /// Ingests a captured transaction into <paramref name="data"/>, adding the new
    /// <c>Expense</c>/<c>Revenue</c> and its linked <c>Receipt</c>. Returns the created transaction id,
    /// or <c>null</c> when <see cref="CapturedTransaction.ScanUid"/> was already ingested previously
    /// (restart-safe de-dupe via <c>CompanyData.IngestedScanUids</c>) - in that case nothing is added.
    /// A payload carrying a <see cref="CapturedTransaction.Trip"/> adds a trip to the mileage log instead.
    /// </summary>
    public static string? Ingest(CompanyData data, CapturedTransaction tx, SalesTaxRulesService? rules = null,
        Func<string, DateTime, decimal?>? rateFor = null)
    {
        if (tx.Trip != null)
            return IngestTrip(data, tx.Trip, tx.ScanUid);

        if (tx.Total <= 0)
            throw new ArgumentException("Captured transaction total must be positive.", nameof(tx));

        if (!string.IsNullOrEmpty(tx.ScanUid)
            && (data.IngestedScanUids.Contains(tx.ScanUid) || data.Expenses.Any(e => e.PhoneUid == tx.ScanUid)
                || data.Revenues.Any(r => r.PhoneUid == tx.ScanUid)))
            return null;

        var lineItems = BuildLineItems(data, tx);
        var subtotal = tx.Total - tx.Tax;
        var amount = subtotal > 0 ? subtotal : tx.Total;

        // A receipt the scan read no items from still has its total and its photo, and the phone has already told its owner it was added. It goes in as one line for the whole amount.
        if (lineItems.Count == 0)
        {
            lineItems.Add(new LineItem
            {
                Description = string.IsNullOrWhiteSpace(tx.SupplierOrCustomer) ? "Receipt" : tx.SupplierOrCustomer,
                Quantity = 1,
                UnitPrice = amount
            });
        }
        var taxRate = subtotal > 0 && tx.Tax > 0 ? (tx.Tax / subtotal) * 100 : 0;
        var unitPrice = lineItems.Count > 0 ? lineItems.Average(li => li.UnitPrice) : subtotal;
        var description = lineItems.Count > 0 ? lineItems[0].Description : tx.SupplierOrCustomer ?? string.Empty;
        var companyCurrency = string.IsNullOrWhiteSpace(data.Settings.Localization.Currency)
            ? "USD"
            : data.Settings.Localization.Currency;

        var rate = rateFor?.Invoke(companyCurrency, tx.Date) ?? UsdConversion.CachedRate(companyCurrency, tx.Date);
        var id = tx.Type == CapturedTransactionType.Revenue
            ? IngestRevenue(data, tx, lineItems, amount, taxRate, unitPrice, description, companyCurrency, rate, rules)
            : IngestExpense(data, tx, lineItems, amount, taxRate, unitPrice, description, companyCurrency, rate, rules);

        RecordScanUid(data, tx.ScanUid);
        return id;
    }

    /// <summary>Adds a phone trip to the main car with the user as the driver, or returns null when the phone's id was already added.</summary>
    private static string? IngestTrip(CompanyData data, CapturedTrip trip, string scanUid)
    {
        var distance = MileageLog.RoundDistance(trip.Distance);
        if (distance <= 0)
            throw new ArgumentException("A trip's distance must be above zero.", nameof(trip));
        if (string.IsNullOrWhiteSpace(trip.WhereTo) || string.IsNullOrWhiteSpace(trip.Purpose))
            throw new ArgumentException("A trip needs where it went and what it was for.", nameof(trip));

        // IngestedScanUids drops its oldest ids, and the trip itself keeps the phone's id for good.
        if (!string.IsNullOrEmpty(scanUid)
            && (data.IngestedScanUids.Contains(scanUid) || data.Trips.Any(t => t.PhoneUid == scanUid)))
            return null;

        var carId = MileageLog.EnsureMainCar(data).Id;
        var id = new IdGenerator(data).NextTripId();
        data.Trips.Add(new Trip
        {
            Id = id,
            CarId = carId,
            Date = trip.Date.Date,
            WhereTo = trip.WhereTo.Trim(),
            Purpose = trip.Purpose.Trim(),
            Distance = distance,
            PhoneUid = string.IsNullOrEmpty(scanUid) ? null : scanUid,
            CreatedAt = DateTime.UtcNow
        });

        RecordScanUid(data, scanUid);
        return id;
    }

    private static void RecordScanUid(CompanyData data, string scanUid)
    {
        if (string.IsNullOrEmpty(scanUid))
            return;

        data.IngestedScanUids.Add(scanUid);
        if (data.IngestedScanUids.Count > MaxTrackedScanUids)
            data.IngestedScanUids.RemoveRange(0, data.IngestedScanUids.Count - MaxTrackedScanUids);
    }

    private static string IngestExpense(
        CompanyData data, CapturedTransaction tx, List<LineItem> lineItems,
        decimal amount, decimal taxRate, decimal unitPrice, string description, string companyCurrency,
        decimal? rate, SalesTaxRulesService? rules)
    {
        var expenseId = new IdGenerator(data).NextExpenseId(tx.Date);

        var receiptId = new IdGenerator(data).NextReceiptId();

        var expense = new Expense
        {
            Id = expenseId,
            Date = tx.Date,
            SupplierId = FindEntityIdByName(data.Suppliers, s => s.Name, tx.SupplierOrCustomer),
            Description = description,
            LineItems = lineItems,
            Quantity = lineItems.Sum(li => li.Quantity),
            UnitPrice = unitPrice,
            Amount = amount,
            TaxRate = taxRate,
            TaxAmount = tx.Tax,
            Total = tx.Total,
            PaymentMethod = PaymentMethod.Cash,
            ReceiptId = receiptId,
            PhoneUid = PhoneUidOf(tx),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        ScannedTaxMatcher.Apply(data, expense, tx.TaxLines ?? [], rules, newScan: true);
        expense.OriginalCurrency = companyCurrency;
        UsdConversion.Apply(data, expense, rate);

        var receipt = BuildReceipt(tx, receiptId, expenseId, "Expense");

        data.Expenses.Add(expense);
        data.Receipts.Add(receipt);
        return expenseId;
    }

    private static string IngestRevenue(
        CompanyData data, CapturedTransaction tx, List<LineItem> lineItems,
        decimal amount, decimal taxRate, decimal unitPrice, string description, string companyCurrency,
        decimal? rate, SalesTaxRulesService? rules)
    {
        var revenueId = new IdGenerator(data).NextRevenueId(tx.Date);

        var receiptId = new IdGenerator(data).NextReceiptId();

        var revenue = new Revenue
        {
            Id = revenueId,
            Date = tx.Date,
            CustomerId = FindEntityIdByName(data.Customers, c => c.Name, tx.SupplierOrCustomer),
            Description = description,
            LineItems = lineItems,
            Quantity = lineItems.Sum(li => li.Quantity),
            UnitPrice = unitPrice,
            Amount = amount,
            Subtotal = amount,
            TaxRate = taxRate,
            TaxAmount = tx.Tax,
            Total = tx.Total,
            PaymentMethod = PaymentMethod.Cash,
            PaymentStatus = RevenuePaymentStatus.Paid,
            ReceiptId = receiptId,
            PhoneUid = PhoneUidOf(tx),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        ScannedTaxMatcher.Apply(data, revenue, tx.TaxLines ?? [], rules, newScan: true);
        revenue.OriginalCurrency = companyCurrency;
        UsdConversion.Apply(data, revenue, rate);

        var receipt = BuildReceipt(tx, receiptId, revenueId, "Revenue");

        data.Revenues.Add(revenue);
        data.Receipts.Add(receipt);
        return revenueId;
    }

    private static Receipt BuildReceipt(CapturedTransaction tx, string receiptId, string transactionId, string transactionType)
    {
        var imageBytes = DecodeImage(tx.ImageBase64);
        return new Receipt
        {
            Id = receiptId,
            TransactionId = transactionId,
            TransactionType = transactionType,
            FileName = "receipt.jpg",
            FileType = tx.ImageBase64 != null ? "image/jpeg" : string.Empty,
            FileSize = imageBytes?.Length ?? 0,
            FileData = tx.ImageBase64,
            Amount = tx.Total,
            Date = tx.Date,
            Supplier = tx.SupplierOrCustomer ?? string.Empty,
            Source = "Mobile",
            PhoneUid = PhoneUidOf(tx),
            CreatedAt = DateTime.UtcNow
        };
    }

    // The records keep the phone's id for good, while IngestedScanUids drops its oldest ids.
    private static string? PhoneUidOf(CapturedTransaction tx) => string.IsNullOrEmpty(tx.ScanUid) ? null : tx.ScanUid;

    private static byte[]? DecodeImage(string? imageBase64)
    {
        if (string.IsNullOrWhiteSpace(imageBase64))
            return null;

        try
        {
            return Convert.FromBase64String(imageBase64);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Resolves a captured line item's <see cref="LineItem.ProductId"/> by matching
    /// <see cref="CapturedLineItem.ProductName"/> against <c>data.Products</c> (case-insensitive), the
    /// same way the desktop scan flow lets the OCR'd product text resolve to an existing product. Unlike
    /// the ViewModel's scan-review flow, this does not auto-create a new product when there's no match:
    /// that auto-create path is a UI/undo-tracked convenience, out of scope for a background sync
    /// ingest. An unmatched line item is kept with its raw description instead.
    /// </summary>
    private static List<LineItem> BuildLineItems(CompanyData data, CapturedTransaction tx)
    {
        return (tx.LineItems ?? []).Select(li =>
        {
            var product = FindProductByName(data.Products, li.ProductName);
            return new LineItem
            {
                ProductId = product?.Id,
                Description = product?.Name ?? li.Description,
                Quantity = li.Quantity > 0 ? li.Quantity : 1,
                UnitPrice = li.UnitPrice
            };
        }).Where(li => !string.IsNullOrWhiteSpace(li.Description) || li.ProductId != null).ToList();
    }

    private static Product? FindProductByName(List<Product> products, string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;

        return products.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private static string? FindEntityIdByName<T>(List<T> entities, Func<T, string> nameSelector, string? name)
        where T : BaseEntity
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;

        var match = entities.FirstOrDefault(e => string.Equals(nameSelector(e), name, StringComparison.OrdinalIgnoreCase));
        return match?.Id;
    }
}
