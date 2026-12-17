using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services;

/// <summary>
/// Finds and describes the payments that one customer payment was split into across invoices.
/// </summary>
public static class PaymentGroups
{
    /// <summary>
    /// The id that names the whole payment: its group, or its own id when it was recorded alone.
    /// </summary>
    public static string RecordIdOf(Payment payment) => payment.GroupId ?? payment.Id;

    /// <summary>
    /// Every payment that belongs to the record, in list order. Found by group id, so it works
    /// even when the payment the group is named after is gone.
    /// </summary>
    public static List<Payment> Parts(CompanyData data, string recordId) =>
        data.Payments.Where(p => RecordIdOf(p) == recordId).ToList();

    /// <summary>
    /// What to show for the record: one part gives its notes, else its reference number, else
    /// nothing; several parts name the invoices they pay.
    /// </summary>
    public static string Describe(CompanyData data, IReadOnlyList<Payment> parts)
    {
        if (parts.Count == 0)
            return string.Empty;
        if (parts.Count == 1)
        {
            var only = parts[0];
            return !string.IsNullOrEmpty(only.Notes) ? only.Notes : only.ReferenceNumber ?? string.Empty;
        }

        var numbers = parts.Select(p => data.Invoices.FirstOrDefault(i => i.Id == p.InvoiceId)?.InvoiceNumber is { Length: > 0 } n ? n : p.InvoiceId);
        return "Payment for " + string.Join(", ", numbers);
    }
}
