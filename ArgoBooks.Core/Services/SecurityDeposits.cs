using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services;

/// <summary>
/// A security deposit is held for the customer, not earned, so it stays out of revenue unless the
/// business keeps it (docs/Calculations.md §4), and a refund that hands it back comes off nothing.
/// </summary>
public static class SecurityDeposits
{
    /// <summary>The invoice's deposit less what refunds have given back and what was kept as revenue.</summary>
    public static decimal StillHeld(Invoice invoice, IEnumerable<Payment> payments, IEnumerable<Revenue> revenues) =>
        Math.Max(0m, invoice.SecurityDeposit
            - payments.Where(p => p.IsRefund && p.InvoiceId == invoice.Id).Sum(p => p.DepositAmount)
            - revenues.Where(r => r.InvoiceId == invoice.Id && r.IsKeptDeposit).Sum(r => r.Total));

    /// <summary>
    /// How much of a refund gives the deposit back. A refund made in Argo Books names its deposit
    /// part. One made in the provider's dashboard doesn't, and is taken from the deposit first,
    /// which is what a refund on a deposit invoice usually is. Never more than is still held: a
    /// deposit already kept is revenue, so refunding it comes off revenue.
    /// </summary>
    public static decimal RefundPortion(decimal refundAmount, decimal? namedDepositPart, decimal stillHeld) =>
        Math.Max(0m, Math.Min(Math.Min(namedDepositPart ?? refundAmount, refundAmount), stillHeld));

    /// <summary>Records a deposit given back by hand: a credit note for what was still owed, and a refund payment for the rest, up to what was paid.</summary>
    /// <returns>The refund payment, which is money the business has to hand back itself.</returns>
    public static Payment? RecordGivenBack(CompanyData data, Invoice invoice, decimal amount, DateTime date, string note)
    {
        amount = Math.Min(amount, StillHeld(invoice, data.Payments, data.Revenues));
        var owed = Math.Max(0m, invoice.Total - invoice.AmountPaid - invoice.AmountCredited - invoice.AmountWrittenOff);
        var credit = Math.Max(0m, Math.Min(amount, owed));
        var cash = Math.Max(0m, Math.Min(amount - credit, invoice.NetPaid));
        var method = data.Payments
            .Where(p => p.InvoiceId == invoice.Id && !p.IsRefund)
            .Select(p => p.PaymentMethod)
            .FirstOrDefault(PaymentMethod.Other);

        Payment? Record(decimal part, bool isCreditNote)
        {
            if (part <= 0)
                return null;

            var payment = new Payment
            {
                Id = new IdGenerator(data).NextPaymentId(),
                InvoiceId = invoice.Id,
                CustomerId = invoice.CustomerId,
                Date = date,
                Amount = -part,
                PaymentMethod = method,
                Notes = note,
                IsRefund = true,
                IsCreditNote = isCreditNote,
                DepositAmount = part,
                RefundTaxAmount = 0m,
                OriginalCurrency = invoice.OriginalCurrency,
                CreatedAt = DateTime.UtcNow
            };
            UsdConversion.Apply(data, payment, UsdConversion.InvoiceRate(invoice), invoice.IssueDate);
            data.Payments.Add(payment);
            return payment;
        }

        Record(credit, isCreditNote: true);
        var refund = Record(cash, isCreditNote: false);
        InvoiceTotalsService.Recalculate(invoice, data.Payments);
        InvoiceTotalsService.SyncLinkedRevenueStatus(invoice, data.Revenues);
        return refund;
    }
}
