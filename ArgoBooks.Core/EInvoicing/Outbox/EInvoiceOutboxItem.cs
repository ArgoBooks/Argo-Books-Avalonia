namespace ArgoBooks.Core.EInvoicing.Outbox;

/// <summary>Which kind of record an outbox item or incoming match points at.</summary>
public enum EInvoiceDocumentKind
{
    Invoice,
    CorrectionNote,
    SelfInvoice,

    /// <summary>A Mexican payment complement, whose record is on the payment.</summary>
    PaymentComplement
}

/// <summary>What the outbox does with an item.</summary>
public enum EInvoiceOutboxAction
{
    /// <summary>Send the document's file to the tax system or provider.</summary>
    Send,
    /// <summary>Ask for the answer to a document already sent.</summary>
    Poll,
    /// <summary>Send a follow-up the country requires, such as Greece's income classification or Croatia's monthly reports.</summary>
    FollowUp
}

/// <summary>Something waiting to be sent or asked about, saved with the company so it carries on when the file next opens.</summary>
public class EInvoiceOutboxItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [JsonPropertyName("documentKind")]
    public EInvoiceDocumentKind DocumentKind { get; set; }

    [JsonPropertyName("documentId")]
    public string DocumentId { get; set; } = string.Empty;

    [JsonPropertyName("country")]
    public EInvoiceCountry Country { get; set; }

    [JsonPropertyName("action")]
    public EInvoiceOutboxAction Action { get; set; }

    /// <summary>A country's name for a follow-up, such as income-classification or payment-report.</summary>
    [JsonPropertyName("followUp")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FollowUp { get; set; }

    [JsonPropertyName("attempts")]
    public int Attempts { get; set; }

    [JsonPropertyName("createdAt")]
    public DateTime CreatedAt { get; set; }

    [JsonPropertyName("nextAttemptAt")]
    public DateTime NextAttemptAt { get; set; }

    [JsonPropertyName("lastError")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LastError { get; set; }

    /// <summary>The legal limit for this step, which drives the warning a day before.</summary>
    [JsonPropertyName("deadline")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? Deadline { get; set; }
}
