using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Models.Invoices;

/// <summary>Which Indian document is printed, which decides its title, its labels and the blocks it carries.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum IndiaDocumentKind
{
    TaxInvoice,
    BillOfSupply,
    /// <summary>A business with no GST registration: titled Invoice, with HSN codes but no tax.</summary>
    Invoice,
    CreditNote,
    DebitNote,
    /// <summary>The business's own invoice for a purchase from an unregistered supplier on which it pays the GST.</summary>
    SelfInvoice,
    PaymentVoucher
}

/// <summary>Which copy labels an Indian invoice prints.</summary>
public enum IndiaCopyLabel
{
    OriginalForRecipient,
    None,
    /// <summary>The document three times in one file: for the recipient, the transporter and the supplier.</summary>
    ThreeCopies
}

/// <summary>The HSN or SAC code, GST unit and GST rate of one line.</summary>
/// <param name="AmountOnly">A line that changes only the price, such as a credit for a cut in a service, with no quantity or rate.</param>
/// <param name="QuantityLeft">How many a credit note can still credit, printed by the note editor as "2 of 20".</param>
/// <param name="Tcs">The TCS goods on a sale's line, which the editor's paper adds up as the owner types.</param>
public sealed record IndiaLineDetails(string Hsn, string? GstUnit, decimal GstRate, bool AmountOnly = false, decimal? QuantityLeft = null, TcsLineMark? Tcs = null);

/// <summary>What an Indian GST document prints besides the invoice itself, with each line's HSN code and rate in the invoice's line order.</summary>
public sealed record IndiaInvoiceDetails
{
    public IndiaDocumentKind Kind { get; init; } = IndiaDocumentKind.TaxInvoice;

    /// <summary>The business's own GSTIN, or null when it has no GST registration.</summary>
    public string? Gstin { get; init; }

    public required GstState State { get; init; }

    /// <summary>True for a composition dealer, whose bill of supply says it cannot collect tax.</summary>
    public bool IsComposition { get; init; }

    public string? PartyGstin { get; init; }

    public string? PartyPan { get; init; }

    public GstState? PartyState { get; init; }

    public required GstState PlaceOfSupply { get; init; }

    public bool ReverseCharge { get; init; }

    public IReadOnlyList<IndiaLineDetails> Lines { get; init; } = [];

    public string? UpiId { get; init; }

    public string? EwayBillNumber { get; init; }

    public string? VehicleNumber { get; init; }

    /// <summary>The letter of undertaking an exporter files to export without paying IGST.</summary>
    public string? LutNumber { get; init; }

    public string? PortCode { get; init; }

    public string? ShippingBillNumber { get; init; }

    public DateTime? ShippingBillDate { get; init; }

    /// <summary>Where the goods go when it is not the buyer's address, printed as a Ship To block.</summary>
    public Common.Address? ShipTo { get; init; }

    /// <summary>Rupees to one unit of an export invoice's currency, on the invoice date.</summary>
    public decimal? RupeeRate { get; init; }

    public string? OriginalNumber { get; init; }

    public DateTime? OriginalDate { get; init; }

    public string? Reason { get; init; }

    /// <summary>True for a credit note that can no longer reduce GST, which prints no tax.</summary>
    public bool WithoutGst { get; init; }

    public string? PaymentMethod { get; init; }
}
