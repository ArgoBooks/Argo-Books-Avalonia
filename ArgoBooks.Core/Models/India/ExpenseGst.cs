using ArgoBooks.Core.Models.Invoices;

namespace ArgoBooks.Core.Models.India;

/// <summary>A self-invoice or payment voucher the business makes for a purchase: its number, where the number sits in its series, and its date.</summary>
public sealed record GstDocument
{
    [JsonPropertyName("number")]
    public string Number { get; init; } = string.Empty;

    [JsonPropertyName("series")]
    public SeriesNumber Series { get; init; } = new();

    [JsonPropertyName("date")]
    public DateTime Date { get; init; }
}

/// <summary>An Indian company's GST details of an expense: the supplier's own invoice number, and the documents the business makes when it pays the GST itself.</summary>
public sealed record ExpenseGst
{
    /// <summary>The number on the supplier's own invoice, which GSTR-2B lists the purchase under.</summary>
    [JsonPropertyName("supplierInvoiceNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SupplierInvoiceNumber { get; set; }

    /// <summary>The business's own tax invoice for a reverse-charge purchase from a supplier with no GST registration.</summary>
    [JsonPropertyName("selfInvoice")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GstDocument? SelfInvoice { get; set; }

    /// <summary>The voucher the business makes when it pays for a reverse-charge purchase.</summary>
    [JsonPropertyName("paymentVoucher")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GstDocument? PaymentVoucher { get; set; }

    [JsonIgnore]
    public bool IsEmpty => SupplierInvoiceNumber == null && SelfInvoice == null && PaymentVoucher == null;
}
