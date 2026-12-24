using System.Text.Json.Serialization;

namespace ArgoBooks.Shared.Sync.V2;

public enum PhoneOpStatus
{
    /// <summary>In the books and saved.</summary>
    Booked,

    /// <summary>Refused for a reason the user can fix on the phone, such as an invoice that no longer exists.</summary>
    Rejected,

    /// <summary>Kept on the computer because it can't be booked yet, such as a kind this version doesn't know; it is tried again after an update.</summary>
    Held
}

/// <summary>Why an op was rejected or held, as <see cref="PhoneOpResult.Code"/> carries it.</summary>
public static class PhoneOpCodes
{
    public const string NotFound = "NOT_FOUND";
    public const string AlreadyPaid = "ALREADY_PAID";
    public const string Overpayment = "OVERPAYMENT";
    public const string Conflict = "CONFLICT";
    public const string Invalid = "INVALID";
    public const string UnsupportedKind = "UNSUPPORTED_KIND";
    public const string DecryptFailed = "DECRYPT_FAILED";
    public const string PortalNotSetUp = "PORTAL_NOT_SET_UP";
    public const string SendFailed = "SEND_FAILED";
    public const string Error = "ERROR";

    /// <summary>The phone discarded it before the desktop booked it.</summary>
    public const string Cancelled = "CANCELLED";

    /// <summary>A later edit of the same item took its place.</summary>
    public const string Replaced = "REPLACED";

    /// <summary>It was made from another copy of the company's books, such as a Save As copy, so the user checks it first.</summary>
    public const string OtherCopy = "OTHER_COPY";

    /// <summary>The invoice changed on the computer since the phone showed it.</summary>
    public const string InvoiceChanged = "INVOICE_CHANGED";

    /// <summary>A payment was recorded on the computer for the invoice after the phone showed it, so the phone's payment may be the same one.</summary>
    public const string PaymentRecorded = "PAYMENT_RECORDED";

    /// <summary>The tax is as large as the total or larger, which is almost always a misread.</summary>
    public const string CheckTax = "CHECK_TAX";

    /// <summary>The website may still be sending the email from an earlier try, so the desktop asks again when it next tries held items.</summary>
    public const string SendPending = "SEND_PENDING";
}

/// <summary>The kind of record an op made, as <see cref="PhoneOpResult.RecordKind"/> carries it.</summary>
public static class PhoneRecordKinds
{
    public const string Expense = "expense";
    public const string Revenue = "revenue";
    public const string Trip = "trip";
    public const string Invoice = "invoice";
    public const string Payment = "payment";
    public const string Receipt = "receipt";
}

/// <summary>What the desktop did with one op, kept in the company file and sent back to the phone in the snapshot.</summary>
public sealed class PhoneOpResult
{
    [JsonPropertyName("opId")] public string OpId { get; set; } = string.Empty;

    [JsonPropertyName("status")] public PhoneOpStatus Status { get; set; }

    /// <summary>One of <see cref="PhoneOpCodes"/> when the op was rejected or held.</summary>
    [JsonPropertyName("code")] public string? Code { get; set; }

    /// <summary>What happened, in plain words the phone shows as they are.</summary>
    [JsonPropertyName("message")] public string? Message { get; set; }

    /// <summary>One of <see cref="PhoneRecordKinds"/> for the record the op made or changed.</summary>
    [JsonPropertyName("recordKind")] public string? RecordKind { get; set; }

    [JsonPropertyName("recordId")] public string? RecordId { get; set; }

    /// <summary>How the user knows the record, such as the invoice number.</summary>
    [JsonPropertyName("recordLabel")] public string? RecordLabel { get; set; }

    /// <summary>When the desktop decided, in UTC by the desktop's clock.</summary>
    [JsonPropertyName("at")] public DateTime At { get; set; }
}
