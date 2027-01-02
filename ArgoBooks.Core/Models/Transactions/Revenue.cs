using ArgoBooks.Core.Enums;

namespace ArgoBooks.Core.Models.Transactions;

/// <summary>
/// Represents a revenue transaction.
/// </summary>
public class Revenue : Transaction
{
    /// <summary>
    /// Customer ID.
    /// </summary>
    [JsonPropertyName("customerId")]
    public string? CustomerId { get; set; }

    /// <summary>
    /// The line items added up, before the transaction's discount, fees, shipping and tax
    /// (docs/Calculations.md §1). Not the pre-tax amount, which is EffectiveSubtotalUSD.
    /// </summary>
    [JsonPropertyName("subtotal")]
    public decimal Subtotal { get; set; }

    /// <summary>
    /// Collection state: Paid / Complete = fully collected; everything else
    /// is excluded from cash-basis dashboard aggregations. See
    /// docs/Calculations.md §7.
    /// </summary>
    [JsonPropertyName("paymentStatus")]
    public RevenuePaymentStatus PaymentStatus { get; set; } = RevenuePaymentStatus.Paid;

    /// <summary>
    /// Associated invoice ID, if this revenue is linked to an invoice.
    /// </summary>
    [JsonPropertyName("invoiceId")]
    public string? InvoiceId { get; set; }

    /// <summary>
    /// A security deposit the business kept when a rental came back, which makes it revenue
    /// (docs/Calculations.md §4). Linked to the invoice that collected it.
    /// </summary>
    [JsonPropertyName("isKeptDeposit")]
    public bool IsKeptDeposit { get; set; }

    /// <summary>The Shopify order gid a Shopify sync made this sale from, since order names such as #1001 repeat across stores.</summary>
    [JsonPropertyName("shopifyOrderId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ShopifyOrderId { get; set; }

    /// <summary>The Salla order a Salla sync made this sale from.</summary>
    [JsonPropertyName("sallaOrderId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SallaOrderId { get; set; }

    /// <summary>The number of the simplified tax invoice Salla issued and reported to ZATCA for the order, so Argo never reports it again.</summary>
    [JsonPropertyName("sallaInvoiceNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SallaInvoiceNumber { get; set; }

    [JsonPropertyName("sallaInvoiceUuid")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SallaInvoiceUuid { get; set; }

    /// <summary>The receipt details when the money is a nonprofit's donation, or null for any other sale.</summary>
    [JsonPropertyName("gift")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Nonprofit.DonationGift? Gift { get; set; }
}
