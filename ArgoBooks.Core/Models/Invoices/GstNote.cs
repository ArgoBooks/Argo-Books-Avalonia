using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Models.Invoices;

/// <summary>Why a credit or debit note was issued, printed on the note.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GstNoteReason
{
    GoodsReturned,
    PriceReduced,
    Mistake,
    ServiceNotGiven,
    PriceIncreased,
    Other
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GstNoteStatus
{
    Draft,
    Issued,
    Cancelled
}

/// <summary>What happens to the part of a credit note the customer has already paid.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GstNoteSettlement
{
    KeepAsCredit,
    RefundNow
}

/// <summary>One line of a credit or debit note: a line of the original invoice, by how many and by how much before GST.</summary>
public class GstNoteLine
{
    /// <summary>The line of the original invoice this changes.</summary>
    [JsonPropertyName("lineIndex")]
    public int LineIndex { get; set; }

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("productId")]
    public string? ProductId { get; set; }

    [JsonPropertyName("hsn")]
    public string Hsn { get; set; } = string.Empty;

    [JsonPropertyName("gstUnit")]
    public string? GstUnit { get; set; }

    [JsonPropertyName("gstRate")]
    public decimal GstRate { get; set; }

    [JsonPropertyName("taxCodeId")]
    public string? TaxCodeId { get; set; }

    /// <summary>How many came back or were added; 0 for a change in price alone.</summary>
    [JsonPropertyName("quantity")]
    public decimal Quantity { get; set; }

    /// <summary>The amount before GST the line takes off or adds.</summary>
    [JsonPropertyName("taxable")]
    public decimal Taxable { get; set; }

    public GstNoteLine Clone() => (GstNoteLine)MemberwiseClone();
}

/// <summary>A GST credit or debit note correcting a sent tax invoice (CGST Act section 34).</summary>
public class GstNote : IRecord
{
    /// <summary>The note's number, which is also its ID.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("number")]
    public string Number { get; set; } = string.Empty;

    [JsonPropertyName("series")]
    public SeriesNumber? Series { get; set; }

    /// <summary><see cref="IndiaDocumentKind.CreditNote"/> or <see cref="IndiaDocumentKind.DebitNote"/>.</summary>
    [JsonPropertyName("kind")]
    public IndiaDocumentKind Kind { get; set; } = IndiaDocumentKind.CreditNote;

    [JsonPropertyName("date")]
    public DateTime Date { get; set; }

    [JsonPropertyName("invoiceId")]
    public string InvoiceId { get; set; } = string.Empty;

    [JsonPropertyName("customerId")]
    public string CustomerId { get; set; } = string.Empty;

    [JsonPropertyName("reason")]
    public GstNoteReason Reason { get; set; }

    /// <summary>The words printed for <see cref="GstNoteReason.Other"/>.</summary>
    [JsonPropertyName("otherReason")]
    public string? OtherReason { get; set; }

    [JsonPropertyName("lines")]
    public List<GstNoteLine> Lines { get; set; } = [];

    /// <summary>True for a credit note dated after GST on its invoice can no longer be reduced, which changes only what the customer owes.</summary>
    [JsonPropertyName("withoutGst")]
    public bool WithoutGst { get; set; }

    [JsonPropertyName("putBackInStock")]
    public bool PutBackInStock { get; set; }

    [JsonPropertyName("settlement")]
    public GstNoteSettlement Settlement { get; set; }

    [JsonPropertyName("status")]
    public GstNoteStatus Status { get; set; } = GstNoteStatus.Draft;

    [JsonPropertyName("taxable")]
    public decimal Taxable { get; set; }

    /// <summary>CGST and SGST or UTGST, or IGST, for each rate, each above zero.</summary>
    [JsonPropertyName("taxParts")]
    public List<RecordedTaxPart> TaxParts { get; set; } = [];

    [JsonPropertyName("tax")]
    public decimal Tax { get; set; }

    [JsonPropertyName("roundOff")]
    public decimal RoundOff { get; set; }

    [JsonPropertyName("total")]
    public decimal Total { get; set; }

    /// <summary>The credit-note payment that takes the note off the invoice.</summary>
    [JsonPropertyName("creditPaymentId")]
    public string? CreditPaymentId { get; set; }

    /// <summary>The refund payment for the part the customer had already paid, when it was paid back.</summary>
    [JsonPropertyName("refundPaymentId")]
    public string? RefundPaymentId { get; set; }

    /// <summary>The unpaid sale a debit note adds to what the customer owes.</summary>
    [JsonPropertyName("revenueId")]
    public string? RevenueId { get; set; }

    /// <summary>The return that put goods back in stock.</summary>
    [JsonPropertyName("returnId")]
    public string? ReturnId { get; set; }

    [JsonPropertyName("sentAt")]
    public DateTime? SentAt { get; set; }

    [JsonPropertyName("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [JsonPropertyName("updatedAt")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public GstNote Clone()
    {
        var copy = (GstNote)MemberwiseClone();
        copy.Lines = Lines.Select(l => l.Clone()).ToList();
        copy.TaxParts = TaxParts.Select(p => p.Clone()).ToList();
        return copy;
    }

    /// <summary>Copies everything the editor changes from <paramref name="from"/>.</summary>
    public void Take(GstNote from)
    {
        Date = from.Date;
        Reason = from.Reason;
        OtherReason = from.OtherReason;
        Lines = from.Lines.Select(l => l.Clone()).ToList();
        WithoutGst = from.WithoutGst;
        PutBackInStock = from.PutBackInStock;
        Settlement = from.Settlement;
        Taxable = from.Taxable;
        TaxParts = from.TaxParts.Select(p => p.Clone()).ToList();
        Tax = from.Tax;
        RoundOff = from.RoundOff;
        Total = from.Total;
        UpdatedAt = DateTime.UtcNow;
    }
}
