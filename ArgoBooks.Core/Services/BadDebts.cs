using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services;

/// <summary>
/// Writing off what a customer still owes on an invoice as bad debt: a credit note flagged
/// <see cref="Payment.IsBadDebt"/> that clears the balance without moving any money.
/// </summary>
public static class BadDebts
{
    /// <summary>Whether the invoice has a balance that can be written off.</summary>
    public static bool CanWriteOff(Invoice invoice)
    {
        if (invoice.Status is InvoiceStatus.Draft or InvoiceStatus.Cancelled or InvoiceStatus.WrittenOff or InvoiceStatus.Paid
            || invoice.IsPaidInFull)
            return false;

        // A total stored at full precision can leave a fraction of a cent that reads as $0.00.
        var places = CurrencyInfo.GetByCode(invoice.OriginalCurrency).DecimalPlaces;
        return Math.Round(invoice.Balance, places, MidpointRounding.AwayFromZero) > 0;
    }

    /// <summary>The part of the balance that is security deposit still held, which was never revenue and so is neither taxed nor a bad debt.</summary>
    public static decimal DepositPart(CompanyData data, Invoice invoice) =>
        Math.Min(invoice.Balance, SecurityDeposits.StillHeld(invoice, data.Payments, data.Revenues));

    /// <summary>The sales tax inside the invoice's balance, in the invoice's currency.</summary>
    public static decimal TaxPart(CompanyData data, Invoice invoice)
    {
        var revenue = invoice.Balance - DepositPart(data, invoice);
        return Math.Round(revenue - revenue * RefundAggregator.PreTaxShare(invoice), 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>The write-off for the invoice's whole balance. It is not added to the data and has no USD amounts yet.</summary>
    public static Payment Create(CompanyData data, Invoice invoice, DateTime date) => new()
    {
        Id = new IdGenerator(data).NextPaymentId(),
        DepositAmount = DepositPart(data, invoice),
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
