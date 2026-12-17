using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;

namespace ArgoBooks.Tests.Services.Invariants;

/// <summary>Payments recorded together share one customer, currency, date, method and reference, and each pays a different invoice.</summary>
internal static class PaymentGroupChecks
{
    public static void EveryGroupHangsTogether(CompanyData data)
    {
        foreach (var group in data.Payments.Where(p => p.GroupId != null).GroupBy(p => p.GroupId!))
        {
            var parts = group.ToList();
            var first = parts[0];

            if (parts.Any(p => p.CustomerId != first.CustomerId
                               || !string.Equals(p.OriginalCurrency, first.OriginalCurrency, StringComparison.OrdinalIgnoreCase)
                               || p.Date != first.Date
                               || p.PaymentMethod != first.PaymentMethod
                               || p.ReferenceNumber != first.ReferenceNumber))
                throw new InvalidOperationException($"Payment group {group.Key} has parts that differ in customer, currency, date, method or reference.");

            if (parts.Any(p => p.IsRefund || p.IsCreditNote || p.Source == PaymentSource.Online))
                throw new InvalidOperationException($"Payment group {group.Key} holds a refund, credit note or online payment.");

            if (parts.GroupBy(p => p.InvoiceId).Any(g => g.Count() > 1))
                throw new InvalidOperationException($"Payment group {group.Key} pays the same invoice twice.");
        }
    }
}
