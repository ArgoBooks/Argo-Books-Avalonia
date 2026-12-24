using ArgoBooks.Core.Data;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Core.Services.Sync;

/// <summary>Books and sends the invoices a phone asks for.</summary>
public interface IPhoneInvoiceHandler
{
    /// <summary>Builds the invoice and adds it to the books, without sending it.</summary>
    PhoneOpResult Create(CompanyData data, PhoneOp op, InvoiceCreateData payload);

    /// <summary>Emails an invoice already saved in the books, or a reminder for it.</summary>
    Task<PhoneOpResult> SendAsync(CompanyData data, string invoiceId, string? sendTo, string? message, bool reminder, CancellationToken ct,
        string? sendKey = null);
}
