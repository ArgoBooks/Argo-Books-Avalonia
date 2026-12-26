using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services;

/// <summary>
/// Single source of truth for "how much of X has been refunded" calculations.
/// All UI surfaces (revenue page, payments page, dashboard stat cards, charts)
/// route through here so refund deductions stay consistent across the app.
///
/// Cash-basis dating: a refund reduces revenue on the date the refund was
/// issued, not the date of the original payment. Same-day refund nets to zero
/// on that day; multi-day refund leaves the original day's revenue intact and
/// produces a negative on the refund's day.
///
/// Only the part of a refund that was revenue comes off: a security deposit it
/// gave back was never counted (<see cref="Payment.RevenueShare"/>, §8).
/// </summary>
public static class RefundAggregator
{
    /// <summary>
    /// The payments a figure that counts only paid sales takes refunds from: every one but a credit note
    /// whose sale isn't paid yet. Until it is, neither the sale nor its credit note has been counted.
    /// </summary>
    public static IEnumerable<Payment> ForPaidSales(CompanyData data)
    {
        var credited = data.Returns.Where(r => r.CreditNoteId != null).ToList();
        if (credited.Count == 0)
            return data.Payments.Where(p => !p.IsBadDebt);

        var paidSales = data.Revenues.Where(RevenueAggregator.IsCollected).Select(r => r.Id).ToHashSet();
        var waiting = credited
            .Where(r => !paidSales.Contains(r.OriginalTransactionId))
            .Select(r => r.CreditNoteId!)
            .ToHashSet();
        return data.Payments.Where(p => !p.IsBadDebt && !waiting.Contains(p.Id));
    }

    /// <summary>The pre-tax part of the bad debts written off inside [start, end], each converted at its own date: the Bad Debts expense.</summary>
    public static decimal GetBadDebtsPreTaxInDateRangeDisplay(
        IEnumerable<Payment> payments,
        IReadOnlyDictionary<string, Invoice> invoices,
        DateTime start, DateTime end, Func<decimal, DateTime, decimal> toDisplay)
    {
        return payments
            .Where(p => p.IsBadDebt && p.Date >= start && p.Date <= end)
            .Sum(p => toDisplay(PreTaxPortionUSD(p, invoices), p.Date));
    }

    /// <summary>The part of one refund that comes off revenue (USD, positive): all of it but a deposit it gave back.</summary>
    public static decimal RevenuePortionUSD(Payment refund) => Math.Abs(refund.EffectiveAmountUSD) * refund.RevenueShare;

    /// <summary>
    /// USD-normalized variant for dashboard aggregations. Uses Payment.EffectiveAmountUSD
    /// so multi-currency portals roll up consistently.
    /// </summary>
    public static decimal GetRefundedInDateRangeUSD(IEnumerable<Payment> allPayments, DateTime start, DateTime end)
    {
        return allPayments
            .Where(p => p.IsRefund && !p.IsBadDebt && p.Date >= start && p.Date <= end)
            .Sum(RevenuePortionUSD);
    }

    /// <summary>
    /// Display-currency variant of <see cref="GetRefundedInDateRangeUSD"/>: converts each refund at
    /// its OWN date via <paramref name="toDisplay"/> before summing (docs/Calculations.md Rule 4).
    /// Pass <c>CurrencyService.GetDisplayAmount</c>. Equals the USD sum for a USD display currency.
    /// </summary>
    /// <summary>Whether a refund in the range is still waiting for its rate, which a display total counts as 0 and so must show as Pending.</summary>
    public static bool AnyRefundWaiting(IEnumerable<Payment> allPayments, DateTime start, DateTime end) =>
        allPayments.Any(p => p.IsRefund && !p.IsBadDebt && p.IsPendingConversion && p.Date >= start && p.Date <= end);

    /// <summary>Whether a write-off in the range is still waiting for its rate, which the Bad Debts expense counts as 0 and so must show as Pending.</summary>
    public static bool AnyBadDebtWaiting(IEnumerable<Payment> allPayments, DateTime start, DateTime end) =>
        allPayments.Any(p => p.IsBadDebt && p.IsPendingConversion && p.Date >= start && p.Date <= end);

    public static decimal GetRefundedInDateRangeDisplay(
        IEnumerable<Payment> allPayments, DateTime start, DateTime end, Func<decimal, DateTime, decimal> toDisplay)
    {
        return allPayments
            .Where(p => p.IsRefund && !p.IsBadDebt && p.Date >= start && p.Date <= end)
            .Sum(p => toDisplay(RevenuePortionUSD(p), p.Date));
    }

    /// <summary>
    /// Group refund amounts (absolute USD) by the day the refund was issued.
    /// Used by per-day charts that subtract refunds from revenue/profit so
    /// the deduction lands on the refund's own day, not the original payment's.
    /// </summary>
    public static Dictionary<DateTime, decimal> GroupRefundsByDayUSD(
        IEnumerable<Payment> allPayments, DateTime start, DateTime end)
    {
        return allPayments
            .Where(p => p.IsRefund && !p.IsBadDebt && p.Date >= start && p.Date <= end)
            .GroupBy(p => p.Date.Date)
            .ToDictionary(g => g.Key, g => g.Sum(RevenuePortionUSD));
    }

    /// <summary>
    /// The share of an invoice's revenue that was before tax: total less deposit and tax, over total
    /// less deposit, which is what the invoice's revenue counted. It scales the revenue part of a
    /// refund; the deposit part came off nothing. Not Subtotal/Total: Subtotal is the line sum
    /// before an invoice discount and without shipping or fees, so it took the wrong amount off
    /// profit whenever an invoice had any of those. An invoice that is all deposit has no tax.
    /// </summary>
    public static decimal PreTaxShare(Invoice invoice)
    {
        var revenue = invoice.Total - invoice.SecurityDeposit;
        return revenue > 0 ? (revenue - invoice.TaxAmount) / revenue : 1m;
    }

    /// <summary>
    /// The pre-tax USD part of one refund: its revenue part scaled by its invoice's
    /// <see cref="PreTaxShare"/>, or the whole revenue part when the invoice link is missing;
    /// <paramref name="feeReturned"/> is the processing fee it gave back, which carried no tax and so comes off profit whole.
    /// </summary>
    public static decimal PreTaxPortionUSD(Payment refund, IReadOnlyDictionary<string, Invoice> invoicesById, decimal feeReturned = 0m)
    {
        var refundUSD = RevenuePortionUSD(refund);
        if (feeReturned != 0m && refund.Amount != 0)
            return refundUSD - TaxPortionUSD(refund, invoicesById, feeReturned);

        // A refund that recorded its own tax, as one for a returned sale does, uses it rather than its invoice's share.
        if (refund.RefundTaxAmount is { } tax && refund.Amount != 0)
            return refundUSD - Math.Abs(refund.EffectiveAmountUSD) * Math.Abs(tax) / Math.Abs(refund.Amount);

        return !string.IsNullOrEmpty(refund.InvoiceId)
               && invoicesById.TryGetValue(refund.InvoiceId, out var invoice)
               && invoice.Total > 0
            ? refundUSD * PreTaxShare(invoice)
            : refundUSD;
    }

    /// <summary>
    /// The sales tax one refund handed back (USD): its revenue part less the pre-tax part. The
    /// deposit part carried no tax.
    /// </summary>
    public static decimal TaxPortionUSD(Payment refund, IReadOnlyDictionary<string, Invoice> invoicesById, decimal feeReturned = 0m) =>
        feeReturned == 0m
            ? RevenuePortionUSD(refund) - PreTaxPortionUSD(refund, invoicesById)
            : TaxPortion(refund, invoicesById, feeReturned) * Math.Abs(refund.EffectiveAmountUSD) / Math.Abs(refund.Amount);

    /// <summary>The sales tax one refund handed back, positive and in the refund's own currency, worked out as <see cref="TaxPortionUSD"/> is; <paramref name="feeReturned"/> is the processing fee it gave back, which carried no tax.</summary>
    public static decimal TaxPortion(Payment refund, IReadOnlyDictionary<string, Invoice> invoicesById, decimal feeReturned = 0m)
    {
        if (refund.RefundTaxAmount is { } tax && refund.Amount != 0)
            return Math.Abs(tax);

        return !string.IsNullOrEmpty(refund.InvoiceId)
               && invoicesById.TryGetValue(refund.InvoiceId, out var invoice)
               && invoice.Total > 0
            ? Math.Max(0m, Math.Abs(refund.Amount) * refund.RevenueShare - feeReturned) * (1m - PreTaxShare(invoice))
            : 0m;
    }

    /// <summary>The sales before tax one refund gave back, positive and in its own currency: its revenue part less the processing fee it returned, which was never a sale, and less its tax.</summary>
    public static decimal SalesBeforeTax(Payment refund, IReadOnlyDictionary<string, Invoice> invoicesById, decimal feeReturned = 0m) =>
        Math.Max(0m, Math.Abs(refund.Amount) * refund.RevenueShare - feeReturned - TaxPortion(refund, invoicesById, feeReturned));

    /// <summary>The processing fee each money refund gave back, from the payment it refunds, taken in date order since a fee is returned after the rest of its payment.</summary>
    public static Dictionary<Payment, decimal> FeesReturned(IEnumerable<Payment> payments)
    {
        var all = payments.ToList();
        var sources = all.Where(p => !p.IsRefund).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
        var refundedFrom = new Dictionary<string, decimal>();
        var fees = new Dictionary<Payment, decimal>(ReferenceEqualityComparer.Instance);
        foreach (var refund in all.Where(p => p.IsRefund && !p.IsCreditNote).OrderBy(p => p.Date).ThenBy(p => p.CreatedAt).ThenBy(p => p.Id))
        {
            if (refund.RefundedFromPaymentId is not { } id || sources.GetValueOrDefault(id) is not { } source)
                continue;

            var before = refundedFrom.GetValueOrDefault(id);
            var amount = Math.Abs(refund.Amount);
            fees[refund] = FeeReturned(source, before, amount);
            refundedFrom[id] = before + amount;
        }

        return fees;
    }

    /// <summary>The part of a money refund that gives back its payment's processing fee, which is returned after the rest of the payment.</summary>
    internal static decimal FeeReturned(Payment? source, decimal refundedBefore, decimal refund)
    {
        if (source is not { ProcessingFee: > 0 })
            return 0m;

        var feeFree = source.Amount - source.ProcessingFee;
        decimal Beyond(decimal refunded) => Math.Clamp(refunded - feeFree, 0m, source.ProcessingFee);
        return Beyond(refundedBefore + refund) - Beyond(refundedBefore);
    }

    /// <summary>The tax one refund handed back, split over its sale's tax parts in proportion with the leftover cent, and any fraction of a cent, on the largest (docs/Calculations.md §8).</summary>
    public static List<RecordedTaxPart> TaxParts(Payment refund, IReadOnlyList<RecordedTaxPart> saleParts, IReadOnlyDictionary<string, Invoice> invoicesById,
        decimal feeReturned = 0m)
    {
        List<RecordedTaxPart> charged = saleParts.Where(p => !p.ReverseCharge && p.Amount != 0).ToList();
        decimal tax = TaxPortion(refund, invoicesById, feeReturned);
        return charged.Count == 0 ? [] : TaxPartMath.KeepFraction(TaxPartMath.ScaleTo(charged, tax), tax);
    }

    /// <summary>
    /// Pre-tax USD portion of refunds inside [start, end], for profit math.
    /// Each refund's revenue part is scaled by its invoice's <see cref="PreTaxShare"/>
    /// so the tax part of the refund, which was never profit on the revenue side,
    /// isn't subtracted again. Falls back to the full revenue part when
    /// the invoice link is missing.
    /// See docs/Calculations.md §8 for the rationale.
    /// </summary>
    public static decimal GetRefundedPreTaxInDateRangeUSD(
        IEnumerable<Payment> allPayments,
        IReadOnlyDictionary<string, Invoice> invoicesById,
        DateTime start, DateTime end) =>
        GetRefundedPreTaxInDateRangeDisplay(allPayments, invoicesById, start, end, (usd, _) => usd);

    /// <summary>
    /// Display-currency variant of <see cref="GetRefundedPreTaxInDateRangeUSD"/>: converts each
    /// refund's pre-tax USD portion at its OWN date via <paramref name="toDisplay"/> before summing
    /// (docs/Calculations.md Rule 4). Equals the USD sum for a USD display currency.
    /// </summary>
    public static decimal GetRefundedPreTaxInDateRangeDisplay(
        IEnumerable<Payment> allPayments,
        IReadOnlyDictionary<string, Invoice> invoicesById,
        DateTime start, DateTime end, Func<decimal, DateTime, decimal> toDisplay)
    {
        var all = allPayments.ToList();
        var fees = FeesReturned(all);
        return all
            .Where(x => x.IsRefund && !x.IsBadDebt && x.Date >= start && x.Date <= end)
            .Sum(p => toDisplay(PreTaxPortionUSD(p, invoicesById, fees.GetValueOrDefault(p)), p.Date));
    }

    /// <summary>
    /// Pre-tax USD refunds by the day each was issued, for per-day profit (docs/Calculations.md §8).
    /// </summary>
    public static Dictionary<DateTime, decimal> GroupPreTaxRefundsByDayUSD(
        IEnumerable<Payment> allPayments,
        IReadOnlyDictionary<string, Invoice> invoicesById,
        DateTime start, DateTime end)
    {
        var all = allPayments.ToList();
        var fees = FeesReturned(all);
        return all
            .Where(p => p.IsRefund && !p.IsBadDebt && p.Date >= start && p.Date <= end)
            .GroupBy(p => p.Date.Date)
            .ToDictionary(g => g.Key, g => g.Sum(p => PreTaxPortionUSD(p, invoicesById, fees.GetValueOrDefault(p))));
    }

    /// <summary>
    /// The sales tax refunds inside [start, end] handed back (USD), which comes off tax collected on
    /// each refund's own date (docs/Calculations.md §8).
    /// </summary>
    public static decimal GetRefundedTaxInDateRangeUSD(
        IEnumerable<Payment> allPayments,
        IReadOnlyDictionary<string, Invoice> invoicesById,
        DateTime start, DateTime end) =>
        GetRefundedTaxInDateRangeDisplay(allPayments, invoicesById, start, end, (usd, _) => usd);

    /// <summary>
    /// Display-currency variant of <see cref="GetRefundedTaxInDateRangeUSD"/>: each refund's tax part
    /// converted at its OWN date via <paramref name="toDisplay"/> before summing (Rule 4).
    /// </summary>
    public static decimal GetRefundedTaxInDateRangeDisplay(
        IEnumerable<Payment> allPayments,
        IReadOnlyDictionary<string, Invoice> invoicesById,
        DateTime start, DateTime end, Func<decimal, DateTime, decimal> toDisplay,
        IReadOnlyDictionary<Payment, decimal>? feesReturned = null)
    {
        var all = allPayments.ToList();
        feesReturned ??= FeesReturned(all);
        return all
            .Where(x => x.IsRefund && x.Date >= start && x.Date <= end)
            .Sum(p => toDisplay(TaxPortionUSD(p, invoicesById, feesReturned.GetValueOrDefault(p)), p.Date));
    }
}
