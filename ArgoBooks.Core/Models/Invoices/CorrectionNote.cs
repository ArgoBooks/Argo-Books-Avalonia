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
public enum CorrectionNoteStatus
{
    Draft,
    Issued,
    Cancelled
}

/// <summary>What happens to the part of a credit note the customer has already paid.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CorrectionNoteSettlement
{
    KeepAsCredit,
    RefundNow
}

/// <summary>One line of a credit or debit note: a line of the original invoice, by how many and by how much before GST.</summary>
public class CorrectionNoteLine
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

    public CorrectionNoteLine Clone() => (CorrectionNoteLine)MemberwiseClone();
}

/// <summary>What a corrective document does to the invoice it corrects, as the corrective window offers it.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CorrectionKind
{
    /// <summary>Lines or amounts taken off.</summary>
    CreditPart,
    /// <summary>Lines or amounts added.</summary>
    ChargeMore,
    /// <summary>Every line credited.</summary>
    CancelInFull,
    /// <summary>Buyer details, dates or descriptions put right, with no change in amounts.</summary>
    FixDetails
}

/// <summary>A numbered credit or debit note correcting a sent invoice: an Indian GST note (CGST Act section 34), or an e-invoicing country's corrective document.</summary>
public class CorrectionNote : IRecord
{
    /// <summary>The note's number, which is also its ID.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("number")]
    public string Number { get; set; } = string.Empty;

    [JsonPropertyName("series")]
    public SeriesNumber? Series { get; set; }

    /// <summary><see cref="DocumentKind.CreditNote"/> or <see cref="DocumentKind.DebitNote"/>.</summary>
    [JsonPropertyName("kind")]
    public DocumentKind Kind { get; set; } = DocumentKind.CreditNote;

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
    public List<CorrectionNoteLine> Lines { get; set; } = [];

    /// <summary>True for a credit note dated after GST on its invoice can no longer be reduced, which changes only what the customer owes.</summary>
    [JsonPropertyName("withoutGst")]
    public bool WithoutGst { get; set; }

    [JsonPropertyName("putBackInStock")]
    public bool PutBackInStock { get; set; }

    [JsonPropertyName("settlement")]
    public CorrectionNoteSettlement Settlement { get; set; }

    [JsonPropertyName("status")]
    public CorrectionNoteStatus Status { get; set; } = CorrectionNoteStatus.Draft;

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

    /// <summary>What an e-invoicing country's corrective document does, or null for an Indian GST note.</summary>
    [JsonPropertyName("correction")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CorrectionKind? Correction { get; set; }

    /// <summary>The invoice's lines as they stood before this correction, which the corrective document shows beside <see cref="After"/>.</summary>
    [JsonPropertyName("before")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<LineItem>? Before { get; set; }

    /// <summary>The invoice's lines as this correction makes them.</summary>
    [JsonPropertyName("after")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<LineItem>? After { get; set; }

    /// <summary>The reason the corrective document prints, in the business's own words.</summary>
    [JsonPropertyName("reasonText")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReasonText { get; set; }

    /// <summary>How much a Spanish rectificativa moves the IRPF the customer withholds: below zero when it lowers the base.</summary>
    [JsonPropertyName("irpfChange")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal IrpfChange { get; set; }

    /// <summary>The code of the tax authority's reason for the document, such as ZATCA's "returned" or PINT AE's DL8.61.1.D.</summary>
    [JsonPropertyName("reasonCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReasonCode { get; set; }

    /// <summary>The SAT's cancellation motive for a Mexican CFDI cancelled in full: 01 to 04.</summary>
    [JsonPropertyName("satMotive")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SatMotive { get; set; }

    /// <summary>The DIAN concept of a Colombian nota crédito (1 to 6) or nota débito (1 to 4).</summary>
    [JsonPropertyName("dianConcept")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DianConcept { get; set; }

    /// <summary>The Sefin Nacional's motive for cancelling or replacing a Brazilian NFS-e: 1, 2 or 9 to cancel, 01 to 05 or 99 to replace.</summary>
    [JsonPropertyName("nfseMotive")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NfseMotive { get; set; }
    /// <summary>FBR's reason for a Pakistani debit note, such as "Goods returned", with the remarks in <see cref="ReasonText"/>.</summary>
    [JsonPropertyName("fbrReason")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FbrReason { get; set; }

    /// <summary>The country's code for why the note is issued: a Peruvian Catálogo 09 or 10 code, or a Chilean CodRef.</summary>
    [JsonPropertyName("noteReasonCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NoteReasonCode { get; set; }

    /// <summary>The tax system's id for the corrected invoice, such as its KSeF number, SdI identifier or MARK, which the corrective document cites.</summary>
    [JsonPropertyName("originalSystemId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OriginalSystemId { get; set; }

    /// <summary>Where the corrective document stands with its country's e-invoicing system, or null for a note that doesn't go through one.</summary>
    [JsonPropertyName("eInvoice")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EInvoicing.Records.EInvoiceRecord? EInvoice { get; set; }

    /// <summary>The new invoice issued with this correction where the country asks for one, such as Italy's TD01 after a TD04 for the whole invoice.</summary>
    [JsonPropertyName("replacementInvoiceId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReplacementInvoiceId { get; set; }

    [JsonPropertyName("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [JsonPropertyName("updatedAt")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public CorrectionNote Clone()
    {
        var copy = (CorrectionNote)MemberwiseClone();
        copy.Lines = Lines.Select(l => l.Clone()).ToList();
        copy.TaxParts = TaxParts.Select(p => p.Clone()).ToList();
        copy.Before = Before?.Select(l => l.Clone()).ToList();
        copy.After = After?.Select(l => l.Clone()).ToList();
        return copy;
    }

    /// <summary>Copies everything the editor changes from <paramref name="from"/>.</summary>
    public void Take(CorrectionNote from)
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
        Correction = from.Correction;
        Before = from.Before?.Select(l => l.Clone()).ToList();
        After = from.After?.Select(l => l.Clone()).ToList();
        ReasonText = from.ReasonText;
        ReasonCode = from.ReasonCode;
        SatMotive = from.SatMotive;
        DianConcept = from.DianConcept;
        IrpfChange = from.IrpfChange;
        FbrReason = from.FbrReason;
        Tax = from.Tax;
        RoundOff = from.RoundOff;
        Total = from.Total;
        UpdatedAt = DateTime.UtcNow;
    }
}
