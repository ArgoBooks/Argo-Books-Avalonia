namespace ArgoBooks.Core.Models.Invoices;

/// <summary>Which kind of document is numbered or printed: an Indian GST document, or an invoice or correction in a country with e-invoicing.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DocumentKind
{
    TaxInvoice,
    BillOfSupply,
    /// <summary>An invoice. In India, from a business with no GST registration: titled Invoice, with HSN codes but no tax.</summary>
    Invoice,
    CreditNote,
    DebitNote,
    /// <summary>The business's own invoice for a purchase from an unregistered supplier on which it pays the GST.</summary>
    SelfInvoice,
    PaymentVoucher,
    /// <summary>The series an e-invoicing country's corrective documents take when they are numbered apart from its invoices.</summary>
    CorrectiveInvoice
}
