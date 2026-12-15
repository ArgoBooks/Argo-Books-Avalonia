using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services;

/// <summary>
/// Writing off what a customer still owes on an invoice as bad debt: a credit note flagged
/// <see cref="Payment.IsBadDebt"/> that clears the balance without moving any money.
/// </summary>
public static class BadDebts
{
    /// <summary>Whether the invoice has a balance that can be written off.</summary>
    public static bool CanWriteOff(Invoice invoice) =>
        invoice.Status is not (InvoiceStatus.Draft or InvoiceStatus.Cancelled or InvoiceStatus.WrittenOff)
        && invoice.Balance > 0;

    /// <summary>The sales tax inside <paramref name="amount"/> of the invoice's balance, in the invoice's currency.</summary>
    public static decimal TaxPart(Invoice invoice, decimal amount) =>
        Math.Round(amount - amount * RefundAggregator.PreTaxShare(invoice), 2, MidpointRounding.AwayFromZero);

    /// <summary>The write-off for the invoice's whole balance. It is not added to the data and has no USD amounts yet.</summary>
    public static Payment Create(CompanyData data, Invoice invoice, DateTime date) => new()
    {
        Id = new IdGenerator(data).NextPaymentId(),
        InvoiceId = invoice.Id,
        CustomerId = invoice.CustomerId ?? "",
        Date = date.Date,
        Amount = -invoice.Balance,
        PaymentMethod = PaymentMethod.Other,
        Notes = "Written off as bad debt.",
        IsRefund = true,
        IsCreditNote = true,
        IsBadDebt = true,
        OriginalCurrency = invoice.OriginalCurrency,
        RefundTaxAmount = null,
        CreatedAt = DateTime.UtcNow
    };

    /// <summary>Recomputes the invoice's totals and status after a write-off is added or removed, and the sale's collected state.</summary>
    public static void Recalculate(CompanyData data, Invoice invoice)
    {
        InvoiceTotalsService.Recalculate(invoice, data.Payments);
        InvoiceTotalsService.SyncLinkedRevenueStatus(invoice, data.Revenues);
    }
}
