using System.Globalization;
using System.Runtime.CompilerServices;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Philippines;

/// <summary>
/// Annex B item 8 for a registered CAS: a posted record is voided, never modified. An invoice is posted once it leaves draft,
/// and a purchase once it is entered; a voided invoice stays in the list as cancelled and a voided purchase moves to the void store.
/// </summary>
public static class BirVoids
{
    private const string InvoiceKey = "I:";
    private const string PurchaseKey = "E:";
    private const string VoidedInvoiceKey = "X:";

    public static bool IsPosted(Invoice invoice) => invoice.Status is not (InvoiceStatus.Draft or InvoiceStatus.Cancelled);

    /// <summary>True once the company has applied for or holds its CAS certificate, from when its posted records are only voided.</summary>
    public static bool Applies(CompanyData? data) =>
        BirPack.IsOn(data) && data!.Settings.Company.Philippines?.Cas is { } cas && (cas.AppliedOn != null || !string.IsNullOrWhiteSpace(cas.AcNumber));

    /// <summary>True when the invoice can only be voided, not edited or deleted.</summary>
    public static bool Locks(CompanyData? data, Invoice? invoice) => invoice != null && Applies(data) && IsPosted(invoice);

    /// <summary>True when the purchase can only be voided, not edited or deleted.</summary>
    public static bool Locks(CompanyData? data, Expense? purchase) => purchase != null && Applies(data);

    /// <summary>The voids the company has made, by record.</summary>
    public static HashSet<string> VoidKeys(CompanyData? data) =>
        [.. (Applies(data) ? data!.Settings.Company.Philippines!.Voids : []).Select(v => $"{v.Kind}:{v.RecordId}")];

    public static BirVoid? VoidOf(CompanyData? data, string recordId, BirVoidKind kind) =>
        data?.Settings.Company.Philippines?.Voids.FirstOrDefault(v => v.Kind == kind && v.RecordId == recordId);

    /// <summary>The voids made in a period, by the day they were voided, oldest first.</summary>
    public static IReadOnlyList<BirVoid> Between(CompanyData data, DateTime from, DateTime to) =>
    [
        .. (data.Settings.Company.Philippines?.Voids ?? []).Where(v => v.VoidedAt.ToLocalTime().Date >= from.Date && v.VoidedAt.ToLocalTime().Date <= to.Date)
            .OrderBy(v => v.VoidedAt)
    ];

    /// <summary>The void report BIR lists among a CAS's reports: every record voided in the year, with the reason, who voided it and when.</summary>
    public static BirSheet Report(CompanyData data, int year)
    {
        var sheet = new BirSheet
        {
            Title = "Void Report",
            Period = BirDocuments.PeriodText(new DateTime(year, 1, 1), new DateTime(year, 12, 31)),
            FileName = $"Void Report {year}",
            Columns = [new("Date Voided", 84), new("Record", 110), new("Date", 60), new("Customer or Supplier", 140), new("Amount", 76, Right: true), new("Voided By", 86), new("Reason", 196)],
            Empty = "Nothing was voided in this period.",
        };
        foreach (BirVoid entry in Between(data, new DateTime(year, 1, 1), new DateTime(year, 12, 31)))
        {
            sheet.Rows.Add(new BirRow(BirRowKind.Line,
            [
                entry.VoidedAt.ToLocalTime().ToString("MM/dd/yyyy h:mm tt", CultureInfo.InvariantCulture), Title(entry), entry.Date.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture),
                entry.Party, entry.Amount.ToString("#,##0.00", CultureInfo.InvariantCulture), entry.VoidedBy, entry.Reason,
            ]));
        }

        return sheet;
    }

    /// <summary>What the void report and the audit trail call a voided record, such as "Service invoice SI-000146".</summary>
    public static string Title(BirVoid entry) => entry.Kind == BirVoidKind.Invoice ? $"Service invoice {entry.Number}" : $"Purchase {entry.Number}";

    /// <summary>A new record for a void, made before the record itself is changed.</summary>
    public static BirVoid For(CompanyData data, Invoice invoice, string reason, string by, DateTime at)
    {
        var customer = data.GetCustomer(invoice.CustomerId);
        return new BirVoid
        {
            Kind = BirVoidKind.Invoice, RecordId = invoice.Id, Number = invoice.InvoiceNumber, Date = invoice.IssueDate,
            Party = customer?.CompanyName is { Length: > 0 } company ? company : customer?.Name ?? string.Empty,
            Amount = invoice.Total, Reason = reason.Trim(), VoidedBy = by, VoidedAt = at
        };
    }

    public static BirVoid For(CompanyData data, Expense purchase, string reason, string by, DateTime at) => new()
    {
        Kind = BirVoidKind.Purchase, RecordId = purchase.Id, Number = string.IsNullOrWhiteSpace(purchase.ReferenceNumber) ? purchase.Id : purchase.ReferenceNumber,
        Date = purchase.Date, Party = data.GetSupplier(purchase.SupplierId ?? string.Empty)?.Name ?? purchase.Description,
        Amount = purchase.Total, Reason = reason.Trim(), VoidedBy = by, VoidedAt = at, Purchase = purchase
    };

    /// <summary>What each posted record holds that its books print, keyed by record, or nothing when the company keeps no BIR books.</summary>
    public static Dictionary<string, string> Fingerprints(CompanyData? data)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (data == null || !Applies(data))
            return result;
        foreach (Invoice invoice in data.Invoices.Where(IsPosted))
        {
            result[InvoiceKey + invoice.Id] = Line(invoice.InvoiceNumber, invoice.IssueDate, Ref(data.GetCustomer(invoice.CustomerId), invoice.CustomerId), invoice.OriginalCurrency,
                invoice.Subtotal, invoice.TaxAmount, invoice.Total, invoice.DiscountAmount, invoice.ShippingAmount, Lines(data, invoice.LineItems));
        }

        foreach (Invoice voided in data.Invoices.Where(i => i.Status == InvoiceStatus.Cancelled && VoidOf(data, i.Id, BirVoidKind.Invoice) != null))
            result[VoidedInvoiceKey + voided.Id] = voided.InvoiceNumber;

        foreach (Expense purchase in data.Expenses)
        {
            result[PurchaseKey + purchase.Id] = Line(purchase.ReferenceNumber, purchase.Date, Ref(data.GetSupplier(purchase.SupplierId ?? string.Empty), purchase.SupplierId),
                purchase.OriginalCurrency, purchase.Description, purchase.Total, purchase.TaxAmount, purchase.Discount, purchase.ShippingCost, Lines(data, purchase.LineItems));
        }

        return result;
    }

    /// <summary>True when a posted record may leave the fingerprints: it went through a void. A voided invoice never leaves.</summary>
    public static bool MayLeave(CompanyData? data, string key) =>
        key.StartsWith(InvoiceKey, StringComparison.Ordinal) ? VoidOf(data, key[InvoiceKey.Length..], BirVoidKind.Invoice) != null
        : key.StartsWith(PurchaseKey, StringComparison.Ordinal) && VoidOf(data, key[PurchaseKey.Length..], BirVoidKind.Purchase) != null;

    /// <summary>True when the key is an invoice's rather than a purchase's.</summary>
    public static bool IsInvoiceKey(string key) => !key.StartsWith(PurchaseKey, StringComparison.Ordinal);

    // A customer, supplier or product is known by the object rather than its id, so renaming its id leaves the records that point at it unchanged.
    private static string Ref(object? entity, string? id) => entity == null ? id ?? string.Empty : "#" + RuntimeHelpers.GetHashCode(entity).ToString(CultureInfo.InvariantCulture);

    private static string Lines(CompanyData data, List<LineItem> lines) =>
        string.Join(";", lines.Select(l => Line(l.Description, l.Quantity, l.UnitPrice, l.Discount, l.TaxCodeId, Ref(l.ProductId == null ? null : data.GetProduct(l.ProductId), l.ProductId))));

    private static string Line(params object?[] values) =>
        string.Join("|", values.Select(v => v switch
        {
            DateTime d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            decimal m => m.ToString(CultureInfo.InvariantCulture),
            _ => v?.ToString() ?? string.Empty
        }));
}
