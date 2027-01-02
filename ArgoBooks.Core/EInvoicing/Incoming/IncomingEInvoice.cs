using ArgoBooks.Core.EInvoicing.Model;

namespace ArgoBooks.Core.EInvoicing.Incoming;

/// <summary>Where a supplier's e-invoice came from.</summary>
public enum IncomingEInvoiceSource
{
    /// <summary>Fetched from the tax system or provider.</summary>
    TaxSystem,
    /// <summary>Read from a mailbox Argo watches.</summary>
    Email,
    /// <summary>Added by the business as a file.</summary>
    File
}

public enum IncomingEInvoiceStatus
{
    New,
    AddedAsExpense,
    MatchedToExpense,
    /// <summary>Read, but something needs the business's eye, such as a PDF with no invoice data inside.</summary>
    NeedsALook,
    Rejected
}

/// <summary>A supplier's e-invoice waiting in the incoming window, or already turned into an expense.</summary>
public class IncomingEInvoice
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [JsonPropertyName("country")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EInvoiceCountry? Country { get; set; }

    [JsonPropertyName("source")]
    public IncomingEInvoiceSource Source { get; set; }

    [JsonPropertyName("receivedAt")]
    public DateTime ReceivedAt { get; set; }

    [JsonPropertyName("supplierName")]
    public string SupplierName { get; set; } = string.Empty;

    /// <summary>The supplier's VAT ID or national tax number, which matches it to a supplier.</summary>
    [JsonPropertyName("supplierTaxId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SupplierTaxId { get; set; }

    [JsonPropertyName("number")]
    public string Number { get; set; } = string.Empty;

    [JsonPropertyName("issueDate")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? IssueDate { get; set; }

    [JsonPropertyName("dueDate")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? DueDate { get; set; }

    [JsonPropertyName("total")]
    public decimal Total { get; set; }

    [JsonPropertyName("currency")]
    public string Currency { get; set; } = "EUR";

    /// <summary>The tax system's own number for it, such as its KSeF number, MARK, SdI identifier or ANAF download id.</summary>
    [JsonPropertyName("systemId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SystemId { get; set; }

    [JsonPropertyName("format")]
    public EInvoiceSourceFormat Format { get; set; }

    [JsonPropertyName("profile")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Profile { get; set; }

    [JsonPropertyName("fileName")]
    public string FileName { get; set; } = string.Empty;

    /// <summary>The original file, which is kept on the expense it becomes.</summary>
    [JsonPropertyName("file")]
    public byte[] File { get; set; } = [];

    /// <summary>Which invoice of a file holding several this is, counted from 0; null for a file holding one.</summary>
    [JsonPropertyName("part")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Part { get; set; }

    [JsonPropertyName("status")]
    public IncomingEInvoiceStatus Status { get; set; }

    [JsonPropertyName("expenseId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ExpenseId { get; set; }

    [JsonPropertyName("rejectedReason")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RejectedReason { get; set; }

    /// <summary>Why it needs a look, in plain English.</summary>
    [JsonPropertyName("note")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Note { get; set; }

    /// <summary>True while its expense classification waits to reach the tax system, as Greece's myDATA asks for each supplier invoice.</summary>
    [JsonPropertyName("classificationPending")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ClassificationPending { get; set; }

    /// <summary>The number the tax system gave the expense classification.</summary>
    [JsonPropertyName("classificationMark")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ClassificationMark { get; set; }

    /// <summary>What the SAT last said about a Mexican CFDI: whether it is current or cancelled, and where a cancellation stands.</summary>
    [JsonPropertyName("satStatus")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Mexican.CfdiSatStatus? SatStatus { get; set; }

    /// <summary>A French supplier invoice's lifecycle: the platforms' statuses and the ones this business set as its customer.</summary>
    [JsonPropertyName("france")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public French.FrenchInvoiceTrack? France { get; set; }
}
