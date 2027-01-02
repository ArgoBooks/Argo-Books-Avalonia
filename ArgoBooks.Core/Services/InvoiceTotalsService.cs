using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services;

/// <summary>
/// Single point of truth for recomputing the stored totals on an
/// <see cref="Invoice"/> from its <see cref="Payment"/> rows.
///
/// Payments are added from several places (portal sync, spreadsheet import,
/// manual entry), and a path that updates the fields itself can miss one and
/// let the stored totals drift. Anything that mutates an invoice's payments
/// should call <see cref="RecalculateFromPayments"/> followed by
/// <see cref="RecalculateStatus"/>.
///
/// See docs/Calculations.md §5 for the field semantics.
/// </summary>
public static class InvoiceTotalsService
{
    /// <summary>
    /// Derive AmountPaid, AmountRefunded, Balance, and BalanceUSD from the
    /// Payment rows tied to this invoice. Idempotent.
    /// </summary>
    public static void RecalculateFromPayments(
        Invoice invoice, IEnumerable<Payment> allPayments)
    {
        var invoicePayments = allPayments.Where(p => p.InvoiceId == invoice.Id).ToList();
        var sums = SumInInvoiceCurrency(invoice, invoicePayments);
        invoice.AmountPaid = sums.Paid;
        invoice.AmountRefunded = sums.Refunded;
        invoice.AmountCredited = sums.Credited;
        invoice.AmountWrittenOff = sums.WrittenOff;

        // Balance: remaining owed. Refunds don't raise the balance, once the customer paid, returning their money doesn't make them owe again.
        invoice.Balance = BalanceFrom(invoice, sums);

        // Keep USD fields in sync when we have a conversion ratio.
        var settledByPayments = invoicePayments.Where(p => (!p.IsRefund && p.Amount > 0) || p.IsCreditNote).ToList();
        if (invoice.TotalUSD > 0 && invoice.Total > 0 && settledByPayments.All(p => MatchesInvoiceCurrency(invoice, p)))
        {
            // What is still owed is valued at the invoice's own rate, as the receivables report values it, so a rate that moved by the payment date leaves nothing behind.
            invoice.BalanceUSD = invoice.TotalUSD * invoice.Balance / invoice.Total;
        }
        else if (invoice.TotalUSD > 0)
        {
            var totalPaidUSD = invoicePayments
                .Where(p => !p.IsRefund && p.Amount > 0)
                .Sum(p => p.EffectiveAmountUSD);
            var creditedUSD = invoicePayments
                .Where(p => p.IsCreditNote && !p.IsBadDebt)
                .Sum(p => Math.Abs(p.EffectiveAmountUSD));
            var writtenOffUSD = invoicePayments
                .Where(p => p.IsBadDebt)
                .Sum(p => Math.Abs(p.EffectiveAmountUSD));
            invoice.BalanceUSD = Math.Max(0, invoice.TotalUSD - totalPaidUSD - creditedUSD - writtenOffUSD);
        }
    }

    /// <summary>
    /// What the invoice still owes by the same rule as <see cref="Invoice.Balance"/>, counting only
    /// payments whose Id is not in <paramref name="leaveOut"/>. Changes nothing on the invoice.
    /// </summary>
    public static decimal Owes(Invoice invoice, IEnumerable<Payment> payments, IReadOnlySet<string>? leaveOut = null)
    {
        var counted = payments.Where(p => p.InvoiceId == invoice.Id && (leaveOut is null || !leaveOut.Contains(p.Id)));
        return BalanceFrom(invoice, SumInInvoiceCurrency(invoice, counted));
    }

    // Tax a customer withholds goes to the tax office for the business, IRPF in Spain, ISS in Brazil and creditable tax in the Philippines, so the customer never owes it.
    private static decimal BalanceFrom(Invoice invoice, (decimal Paid, decimal Refunded, decimal Credited, decimal WrittenOff) sums) =>
        Math.Max(0, invoice.Total - (invoice.Spain?.Withheld ?? 0m) - (invoice.Brazil is { IssWithheld: true } brazil ? brazil.IssAmount : 0m)
            - (invoice.BirCwt?.Tax ?? 0m) - sums.Paid - sums.Credited - sums.WrittenOff);

    // A missing currency counts as USD and the codes compare without regard to case, as the payment portal compares them.
    private static bool MatchesInvoiceCurrency(Invoice invoice, Payment p) =>
        string.Equals(
            string.IsNullOrEmpty(p.OriginalCurrency) ? "USD" : p.OriginalCurrency,
            string.IsNullOrEmpty(invoice.OriginalCurrency) ? "USD" : invoice.OriginalCurrency,
            StringComparison.OrdinalIgnoreCase);

    private static (decimal Paid, decimal Refunded, decimal Credited, decimal WrittenOff) SumInInvoiceCurrency(
        Invoice invoice, IEnumerable<Payment> invoicePayments)
    {
        var inCurrency = invoicePayments.Where(p => MatchesInvoiceCurrency(invoice, p)).ToList();

        // Paid is gross positive payments; Refunded excludes credit notes because a credit note returned no money.
        return (
            inCurrency.Where(p => !p.IsRefund && p.Amount > 0).Sum(p => p.Amount),
            inCurrency.Where(p => p.IsRefund && !p.IsCreditNote).Sum(p => Math.Abs(p.Amount)),
            inCurrency.Where(p => p.IsCreditNote && !p.IsBadDebt).Sum(p => Math.Abs(p.Amount)),
            inCurrency.Where(p => p.IsBadDebt).Sum(p => Math.Abs(p.Amount)));
    }

    /// <summary>
    /// Counts an invoice's revenue as collected once the invoice is paid in full, and not before
    /// (docs/Calculations.md §7). Called after <see cref="Recalculate"/> by every path that
    /// records or removes a payment on an invoice, so one paid by hand counts the same as one
    /// paid online.
    /// </summary>
    public static void SyncLinkedRevenueStatus(Invoice invoice, IEnumerable<Revenue> revenues)
    {
        var status = invoice.IsPaidInFull ? RevenuePaymentStatus.Paid : RevenuePaymentStatus.Unpaid;
        foreach (var revenue in revenues.Where(r => r.InvoiceId == invoice.Id))
            revenue.PaymentStatus = status;
    }

    /// <summary>
    /// Recompute the invoice's stored Status from AmountPaid / AmountRefunded / AmountWrittenOff,
    /// as Paid / Partial / PartiallyRefunded / Refunded / WrittenOff. Lifecycle states
    /// (Draft / Pending / Sent / Viewed / Cancelled / Overdue) are owned by the
    /// surfaces that drive them: one is left only once a payment or refund has
    /// happened, and is remembered in <see cref="Invoice.StatusBeforePayment"/>
    /// so the invoice goes back to it when every payment is removed again.
    /// </summary>
    public static void RecalculateStatus(Invoice invoice)
    {
        var hasPayments = invoice.AmountPaid > 0 || invoice.AmountRefunded > 0 || invoice.AmountCredited > 0 || invoice.AmountWrittenOff > 0;
        if (invoice.Status == InvoiceStatus.Draft
            || invoice.Status == InvoiceStatus.Pending
            || invoice.Status == InvoiceStatus.Sent
            || invoice.Status == InvoiceStatus.Viewed
            || invoice.Status == InvoiceStatus.Cancelled
            || invoice.Status == InvoiceStatus.Overdue)
        {
            // Lifecycle states are external, only re-evaluate once a
            // payment or refund has actually happened.
            if (!hasPayments)
                return;
            invoice.StatusBeforePayment = invoice.Status;
        }
        else if (!hasPayments && invoice.StatusBeforePayment is { } before)
        {
            // Every payment was deleted, undone or moved to another invoice, so it is owed again.
            invoice.Status = before;
            invoice.StatusBeforePayment = null;
            return;
        }

        var places = CurrencyInfo.GetByCode(invoice.OriginalCurrency).DecimalPlaces;
        // An invoice the customer paid in full after a write-off reads Paid, so a write-off only wins while payments and credits fall short of the total.
        if (invoice.AmountWrittenOff > 0 && Math.Round(invoice.Balance, places, MidpointRounding.AwayFromZero) == 0 && !invoice.IsPaidInFull)
        {
            invoice.Status = InvoiceStatus.WrittenOff;
            return;
        }

        // A write-off that no longer covers the balance leaves the invoice owed, so it reads Sent, Partial or Overdue again.
        if (invoice.Status == InvoiceStatus.WrittenOff)
            invoice.Status = invoice.StatusBeforePayment ?? InvoiceStatus.Sent;

        if (invoice.AmountRefunded > 0 && invoice.AmountPaid > 0)
        {
            invoice.Status = RefundedStatus(invoice);
            return;
        }

        // Invoice.IsPaidInFull rather than Balance <= 0, because a fraction of a cent reads as $0.00 while leaving the invoice Partial and then Overdue.
        // One settled by a credit note counts as paid, as accounting software shows an invoice a credit note closes.
        if (invoice.IsPaidInFull && (invoice.AmountPaid > 0 || invoice.AmountCredited > 0))
        {
            invoice.Status = InvoiceStatus.Paid;
            return;
        }

        if (invoice.AmountPaid > 0)
        {
            invoice.Status = InvoiceStatus.Partial;
        }
    }

    /// <summary>
    /// Which refund status an invoice with refunds has (docs/Calculations.md §6).
    ///
    /// The refund-status rule has two competing inputs:
    ///   (a) Processing fees make AmountPaid &gt; Total even when a single
    ///       full refund returns the entire invoice value (refunds don't
    ///       include the fee). Status should be Refunded.
    ///   (b) A second payment after a refund also makes AmountPaid &gt;&gt; Total,
    ///       but the refund history should stay visible. Status should be
    ///       PartiallyRefunded.
    /// The discriminator: net paid (AmountPaid − AmountRefunded). If it's
    /// less than one full invoice value it's fee residue (case a); if it's
    /// at least one full invoice value the customer has paid the invoice
    /// over again on top of the refund (case b).
    /// Tiny epsilon for cent-level float drift.
    /// </summary>
    public static InvoiceStatus RefundedStatus(Invoice invoice)
    {
        // What the customer was to pay once credit notes came off.
        var owedTotal = invoice.Total - invoice.AmountCredited;
        if (invoice.AmountRefunded + 0.01m < owedTotal)
            return InvoiceStatus.PartiallyRefunded;

        // Refund covers a full invoice value. Distinguish "single pay + fee, fully refunded" from "pay → refund → pay again": the latter leaves a net of at least one invoice value.
        var netPaid = invoice.AmountPaid - invoice.AmountRefunded;
        return netPaid + 0.01m < owedTotal
            ? InvoiceStatus.Refunded
            : InvoiceStatus.PartiallyRefunded;
    }

    /// <summary>
    /// The status to show for an invoice (docs/Calculations.md §6), the same one the invoices list
    /// shows: Overdue is derived rather than stored, and a refunded invoice's status is worked out
    /// afresh by <see cref="RefundedStatus"/> in case the stored one is stale. An old file's stored
    /// Overdue that isn't overdue any more shows as Sent.
    /// </summary>
    public static InvoiceStatus DisplayStatus(Invoice invoice)
    {
        if (invoice.IsOverdue)
            return InvoiceStatus.Overdue;
        if (invoice.Status == InvoiceStatus.WrittenOff)
            return InvoiceStatus.WrittenOff;
        if (invoice.AmountRefunded > 0 && invoice.Total > 0)
            return RefundedStatus(invoice);
        return invoice.Status == InvoiceStatus.Overdue ? InvoiceStatus.Sent : invoice.Status;
    }

    /// <summary>
    /// Convenience wrapper: recalc totals, then recalc status. Use this
    /// after any mutation to the invoice's payment list.
    /// </summary>
    public static void Recalculate(Invoice invoice, IEnumerable<Payment> allPayments)
    {
        RecalculateFromPayments(invoice, allPayments);
        RecalculateStatus(invoice);
    }
}
