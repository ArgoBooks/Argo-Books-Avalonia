using System.Text.Json;
using System.Text.Json.Serialization;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Shared.Sync.V2;

/// <summary>One change the phone asks the desktop to make, sealed in an envelope of kind "op" whose id is <see cref="OpId"/>.</summary>
public sealed class PhoneOp
{
    /// <summary>A GUID in "N" format, made once on the phone and kept through every retry, so the desktop books it once.</summary>
    [JsonPropertyName("opId")] public string OpId { get; set; } = string.Empty;

    /// <summary>One of <see cref="PhoneOpKinds"/>.</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = string.Empty;

    /// <summary>When the phone made it, in UTC by the phone's clock, for display only.</summary>
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; set; }

    /// <summary>The phone's install id.</summary>
    [JsonPropertyName("deviceId")] public string DeviceId { get; set; } = string.Empty;

    [JsonPropertyName("appVersion")] public string AppVersion { get; set; } = string.Empty;

    /// <summary>The snapshot revision the phone was showing when the op was made.</summary>
    [JsonPropertyName("baseRevision")] public long BaseRevision { get; set; }

    /// <summary>The lineage of that snapshot, so a desktop can tell the phone saw a newer save of its own file.</summary>
    [JsonPropertyName("baseLineageId")] public string? BaseLineageId { get; set; }

    /// <summary>The ids of earlier versions of the same item this op replaces, oldest first, when the user edited it after sending.</summary>
    [JsonPropertyName("replaces")] public List<string>? Replaces { get; set; }

    /// <summary>The payload for <see cref="Kind"/>: a <see cref="TransactionAddData"/>, <see cref="TripAddData"/> and so on.</summary>
    [JsonPropertyName("data")] public JsonElement Data { get; set; }

    public static PhoneOp Create<T>(string kind, T data, string deviceId, string appVersion, long baseRevision, string? baseLineageId) => new()
    {
        OpId = Guid.NewGuid().ToString("N"),
        Kind = kind,
        CreatedAt = DateTime.UtcNow,
        DeviceId = deviceId,
        AppVersion = appVersion,
        BaseRevision = baseRevision,
        BaseLineageId = baseLineageId,
        Data = JsonSerializer.SerializeToElement(data, SyncJson.Options)
    };

    /// <summary>Reads <see cref="Data"/> as <typeparamref name="T"/>, throwing <see cref="JsonException"/> when it is missing or not that shape.</summary>
    public T DataAs<T>() => Data.ValueKind == JsonValueKind.Undefined
        ? throw new JsonException($"The {Kind} op has no data.")
        : Data.Deserialize<T>(SyncJson.Options) ?? throw new JsonException($"The {Kind} op's data is null.");
}

/// <summary>The kinds of change a phone can ask for; the snapshot lists the ones the desktop takes.</summary>
public static class PhoneOpKinds
{
    public const string ExpenseAdd = "expense.add";
    public const string RevenueAdd = "revenue.add";
    public const string TripAdd = "trip.add";
    public const string ReceiptAttach = "receipt.attach";
    public const string PaymentRecord = "payment.record";
    public const string InvoiceCreate = "invoice.create";
    public const string InvoiceRemind = "invoice.remind";

    /// <summary>The phone discarded an item it sent; its data is an <see cref="OpCancelData"/>.</summary>
    public const string OpCancel = "op.cancel";

    public static IReadOnlyList<string> All { get; } =
        [ExpenseAdd, RevenueAdd, TripAdd, ReceiptAttach, PaymentRecord, InvoiceCreate, InvoiceRemind, OpCancel];

    public static bool IsKnown(string? kind) => kind != null && All.Contains(kind, StringComparer.Ordinal);
}

/// <summary>Asks the desktop not to book an item the phone sent, under any of its ids, unless it already did.</summary>
public sealed class OpCancelData
{
    /// <summary>Every id the item was sent under, oldest first.</summary>
    [JsonPropertyName("opIds")] public List<string> OpIds { get; set; } = [];
}

/// <summary>Where a phone write came from, as <see cref="TransactionAddData.Source"/> carries it.</summary>
public static class PhoneOpSources
{
    public const string Scan = "scan";
    public const string Manual = "manual";
    public const string Share = "share";
}

/// <summary>A line the phone typed or scanned, in the currency of the record it belongs to.</summary>
public sealed class PhoneLine
{
    /// <summary>The desktop product the line is for, or null for a line the desktop files by its description.</summary>
    [JsonPropertyName("productId")] public string? ProductId { get; set; }

    [JsonPropertyName("description")] public string Description { get; set; } = string.Empty;

    [JsonPropertyName("quantity")] public decimal Quantity { get; set; } = 1;

    [JsonPropertyName("unitPrice")] public decimal UnitPrice { get; set; }
}

/// <summary>A photo or document sent with an op, already downsized by the phone (at most 1700 px on the short side and 4 megapixels, JPEG quality 85).</summary>
public sealed class PhoneReceiptFile
{
    [JsonPropertyName("fileName")] public string FileName { get; set; } = string.Empty;

    [JsonPropertyName("mimeType")] public string MimeType { get; set; } = string.Empty;

    [JsonPropertyName("base64")] public string Base64 { get; set; } = string.Empty;
}

/// <summary>The payload of expense.add and revenue.add.</summary>
public sealed class TransactionAddData
{
    [JsonPropertyName("date")] public DateOnly Date { get; set; }

    /// <summary>The supplier for an expense or the customer for revenue, when the phone picked one from the snapshot.</summary>
    [JsonPropertyName("counterpartyId")] public string? CounterpartyId { get; set; }

    /// <summary>A typed or scanned supplier or customer name, used when <see cref="CounterpartyId"/> is null.</summary>
    [JsonPropertyName("counterpartyName")] public string? CounterpartyName { get; set; }

    /// <summary>The product the whole record is for, when it has no lines of its own.</summary>
    [JsonPropertyName("productId")] public string? ProductId { get; set; }

    /// <summary>A category the user named on the phone, used when <see cref="ProductId"/> is null; the desktop finds it by name or makes it.</summary>
    [JsonPropertyName("newCategoryName")] public string? NewCategoryName { get; set; }

    [JsonPropertyName("description")] public string Description { get; set; } = string.Empty;

    [JsonPropertyName("lines")] public List<PhoneLine> Lines { get; set; } = [];

    [JsonPropertyName("subtotal")] public decimal Subtotal { get; set; }

    [JsonPropertyName("tax")] public decimal Tax { get; set; }

    [JsonPropertyName("total")] public decimal Total { get; set; }

    /// <summary>Each tax line the receipt printed, so the desktop can match its tax codes.</summary>
    [JsonPropertyName("taxLines")] public List<ScannedTaxLine> TaxLines { get; set; } = [];

    /// <summary>The ISO code the amounts are in, or null for the company's own currency.</summary>
    [JsonPropertyName("currency")] public string? Currency { get; set; }

    /// <summary>The desktop's payment method name, such as "Cash", "CreditCard" or "BankTransfer".</summary>
    [JsonPropertyName("paymentMethod")] public string PaymentMethod { get; set; } = "Cash";

    [JsonPropertyName("notes")] public string? Notes { get; set; }

    /// <summary>The receipt or invoice number read off the document, for the desktop to note.</summary>
    [JsonPropertyName("receiptNumber")] public string? ReceiptNumber { get; set; }

    /// <summary>The supplier's sales tax registration number read off the receipt, such as a GST/HST number, for the desktop to note.</summary>
    [JsonPropertyName("supplierTaxNumber")] public string? SupplierTaxNumber { get; set; }

    /// <summary>One of <see cref="PhoneOpSources"/>.</summary>
    [JsonPropertyName("source")] public string Source { get; set; } = PhoneOpSources.Manual;

    [JsonPropertyName("receipt")] public PhoneReceiptFile? Receipt { get; set; }
}

/// <summary>The payload of trip.add, with the distance in the unit the snapshot names.</summary>
public sealed class TripAddData
{
    [JsonPropertyName("date")] public DateOnly Date { get; set; }

    [JsonPropertyName("whereTo")] public string WhereTo { get; set; } = string.Empty;

    [JsonPropertyName("purpose")] public string Purpose { get; set; } = string.Empty;

    [JsonPropertyName("distance")] public decimal Distance { get; set; }

    /// <summary>The car from the snapshot, or null for the business's main car.</summary>
    [JsonPropertyName("carId")] public string? CarId { get; set; }
}

/// <summary>The payload of receipt.attach: a photo for an expense or revenue already in the books.</summary>
public sealed class ReceiptAttachData
{
    [JsonPropertyName("transactionId")] public string TransactionId { get; set; } = string.Empty;

    /// <summary>"expense" or "revenue", since an expense and a sale can share an id.</summary>
    [JsonPropertyName("transactionKind")] public string TransactionKind { get; set; } = string.Empty;

    [JsonPropertyName("receipt")] public PhoneReceiptFile Receipt { get; set; } = new();
}

/// <summary>The payload of payment.record: money received against an invoice, in the invoice's currency.</summary>
public sealed class PaymentRecordData
{
    [JsonPropertyName("invoiceId")] public string InvoiceId { get; set; } = string.Empty;

    [JsonPropertyName("date")] public DateOnly Date { get; set; }

    [JsonPropertyName("amount")] public decimal Amount { get; set; }

    /// <summary>The desktop's payment method name, such as "BankTransfer".</summary>
    [JsonPropertyName("paymentMethod")] public string PaymentMethod { get; set; } = "BankTransfer";

    [JsonPropertyName("reference")] public string? Reference { get; set; }

    [JsonPropertyName("notes")] public string? Notes { get; set; }

    /// <summary>The invoice's revision in the snapshot the phone showed, so the desktop can tell the user when the invoice changed since.</summary>
    [JsonPropertyName("invoiceRevision")] public string? InvoiceRevision { get; set; }

    /// <summary>What the invoice owed, in its own currency, in the snapshot the phone showed.</summary>
    [JsonPropertyName("invoiceBalance")] public decimal? InvoiceBalance { get; set; }

    /// <summary>The ids of the invoice's payments in that snapshot, so the desktop can tell a payment recorded on the computer since; null from an older phone.</summary>
    [JsonPropertyName("seenPaymentIds")] public List<string>? SeenPaymentIds { get; set; }
}

/// <summary>A customer the phone adds while making an invoice.</summary>
public sealed class PhoneNewCustomer
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;

    [JsonPropertyName("email")] public string? Email { get; set; }

    [JsonPropertyName("phone")] public string? Phone { get; set; }

    [JsonPropertyName("address")] public string? Address { get; set; }
}

/// <summary>The totals the phone showed while making an invoice, for display only, since the desktop's tax engine decides the real ones.</summary>
public sealed class PhoneEstimate
{
    [JsonPropertyName("subtotal")] public decimal Subtotal { get; set; }

    [JsonPropertyName("tax")] public decimal Tax { get; set; }

    [JsonPropertyName("total")] public decimal Total { get; set; }
}

/// <summary>The payload of invoice.create: the desktop numbers it, works out its tax and, when <see cref="Send"/> is set, emails it.</summary>
public sealed class InvoiceCreateData
{
    /// <summary>An existing customer, or null when <see cref="NewCustomer"/> is set.</summary>
    [JsonPropertyName("customerId")] public string? CustomerId { get; set; }

    [JsonPropertyName("newCustomer")] public PhoneNewCustomer? NewCustomer { get; set; }

    [JsonPropertyName("issueDate")] public DateOnly IssueDate { get; set; }

    [JsonPropertyName("dueDate")] public DateOnly DueDate { get; set; }

    [JsonPropertyName("lines")] public List<PhoneLine> Lines { get; set; } = [];

    [JsonPropertyName("notes")] public string? Notes { get; set; }

    /// <summary>Whether the desktop emails it once booked; otherwise it is saved as a draft.</summary>
    [JsonPropertyName("send")] public bool Send { get; set; }

    /// <summary>The address to send to, or null for the customer's own.</summary>
    [JsonPropertyName("sendTo")] public string? SendTo { get; set; }

    /// <summary>The customer's address as the phone showed it, so the desktop can tell an address the user typed from one copied from older books; null from an older phone.</summary>
    [JsonPropertyName("shownTo")] public string? ShownTo { get; set; }

    [JsonPropertyName("message")] public string? Message { get; set; }

    [JsonPropertyName("phoneEstimate")] public PhoneEstimate? PhoneEstimate { get; set; }
}

/// <summary>The payload of invoice.remind: email the customer the invoice again.</summary>
public sealed class InvoiceRemindData
{
    [JsonPropertyName("invoiceId")] public string InvoiceId { get; set; } = string.Empty;

    /// <summary>The address to send to, or null for the customer's own.</summary>
    [JsonPropertyName("sendTo")] public string? SendTo { get; set; }

    /// <summary>The customer's address as the phone showed it; null from an older phone.</summary>
    [JsonPropertyName("shownTo")] public string? ShownTo { get; set; }

    [JsonPropertyName("message")] public string? Message { get; set; }

    /// <summary>The invoice's revision in the snapshot the phone showed.</summary>
    [JsonPropertyName("invoiceRevision")] public string? InvoiceRevision { get; set; }
}
