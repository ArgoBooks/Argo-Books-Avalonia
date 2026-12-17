using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Tests.Services.Invariants;

/// <summary>
/// Each invoice's totals and status worked out again from its line items and its payments, straight from the
/// rules in docs/Calculations.md (§4 invoice math, §5 payment totals, §6 status, §7 collected sales), without
/// calling the services that store them.
/// </summary>
internal static class InvoiceChecks
{
    public static List<string> Run(RandomCompany company)
    {
        var failures = new List<string>();
        var data = company.Data;

        foreach (var payment in data.Payments)
        {
            if (!string.IsNullOrEmpty(payment.InvoiceId) && data.Invoices.All(i => i.Id != payment.InvoiceId))
                failures.Add($"payment {payment.Id} belongs to invoice {payment.InvoiceId}, which does not exist");
        }

        foreach (var invoice in data.Invoices)
        {
            void Expect<T>(string what, T expected, T actual)
            {
                if (!EqualityComparer<T>.Default.Equals(expected, actual))
                    failures.Add($"invoice {invoice.Id} ({invoice.InvoiceNumber}): {what}: expected {expected}, got {actual}");
            }

            var payments = data.Payments.Where(p => p.InvoiceId == invoice.Id).ToList();
            var currency = string.IsNullOrEmpty(invoice.OriginalCurrency) ? "USD" : invoice.OriginalCurrency;
            bool InCurrency(Payment p) =>
                string.Equals(string.IsNullOrEmpty(p.OriginalCurrency) ? "USD" : p.OriginalCurrency, currency, StringComparison.OrdinalIgnoreCase);

            // §4: the total from the lines.
            var subtotal = invoice.LineItems.Sum(l => Math.Round(Math.Max(0m, l.Quantity * l.UnitPrice - l.Discount), 2, MidpointRounding.AwayFromZero));
            var discount = Math.Clamp(invoice.DiscountIsPercent ? subtotal * invoice.DiscountAmount / 100m : invoice.DiscountAmount, 0m, subtotal);
            var fee = Math.Max(0m, invoice.CustomFeeIsPercent ? subtotal * invoice.CustomFeeAmount / 100m : invoice.CustomFeeAmount);
            var taxable = Math.Max(0m, subtotal - discount + fee + invoice.ShippingAmount);
            var tax = Math.Max(0m, invoice.TaxIsFixed ? invoice.TaxRate : taxable * invoice.TaxRate / 100m);
            var total = Math.Max(0m, taxable + tax + Math.Max(0m, invoice.SecurityDeposit));
            Expect("subtotal", subtotal, invoice.Subtotal);
            Expect("tax", tax, invoice.TaxAmount);
            Expect("total", total, invoice.Total);

            // §5: what was paid, refunded, credited and written off, in the invoice's own currency.
            var paid = payments.Where(p => !p.IsRefund && p.Amount > 0 && InCurrency(p)).Sum(p => p.Amount);
            var refunded = payments.Where(p => p.IsRefund && !p.IsCreditNote && InCurrency(p)).Sum(p => Math.Abs(p.Amount));
            var credited = payments.Where(p => p.IsCreditNote && !p.IsBadDebt && InCurrency(p)).Sum(p => Math.Abs(p.Amount));
            var writtenOff = payments.Where(p => p.IsBadDebt && InCurrency(p)).Sum(p => Math.Abs(p.Amount));
            var balance = Math.Max(0m, invoice.Total - paid - credited - writtenOff);
            Expect("amount paid", paid, invoice.AmountPaid);
            Expect("amount refunded", refunded, invoice.AmountRefunded);
            Expect("amount credited", credited, invoice.AmountCredited);
            Expect("amount written off", writtenOff, invoice.AmountWrittenOff);
            Expect("balance", balance, invoice.Balance);

            // What is still owed is valued at the invoice's own rate.
            if (invoice.Total > 0 && invoice.TotalUSD > 0)
                Expect("balance in USD", invoice.TotalUSD * balance / invoice.Total, invoice.BalanceUSD);

            // §6: the status.
            var places = CurrencyInfo.GetByCode(currency).DecimalPlaces;
            decimal Round(decimal amount) => Math.Round(amount, places, MidpointRounding.AwayFromZero);
            var paidInFull = invoice.Total > 0 && Round(paid + credited) >= Round(invoice.Total);
            var untouched = invoice.History.Any(h => h.Action == "Sent") ? InvoiceStatus.Sent : InvoiceStatus.Draft;
            InvoiceStatus status;
            if (paid == 0 && refunded == 0 && credited == 0 && writtenOff == 0)
                status = untouched;
            else if (writtenOff > 0 && Round(balance) == 0 && !paidInFull)
                status = InvoiceStatus.WrittenOff;
            else if (refunded > 0 && paid > 0)
            {
                var owed = invoice.Total - credited;
                status = refunded + 0.01m < owed ? InvoiceStatus.PartiallyRefunded
                    : paid - refunded + 0.01m < owed ? InvoiceStatus.Refunded
                    : InvoiceStatus.PartiallyRefunded;
            }
            else if (paidInFull && (paid > 0 || credited > 0))
                status = InvoiceStatus.Paid;
            else if (paid > 0)
                status = InvoiceStatus.Partial;
            else
                status = untouched;
            Expect("status", status, invoice.Status);

            // §7: the sale an invoice made counts as collected once the invoice is paid in full.
            foreach (var sale in data.Revenues.Where(r => r.InvoiceId == invoice.Id && !r.IsKeptDeposit))
            {
                Expect($"collected state of sale {sale.Id}", paidInFull ? RevenuePaymentStatus.Paid : RevenuePaymentStatus.Unpaid, sale.PaymentStatus);
                Expect($"total of sale {sale.Id}", invoice.Total - invoice.SecurityDeposit, sale.Total);
                Expect($"tax of sale {sale.Id}", invoice.TaxAmount, sale.TaxAmount);
            }
        }

        return failures;
    }
}
