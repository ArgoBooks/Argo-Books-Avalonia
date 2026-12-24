using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Portal;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services;

/// <summary>The payment portal as sending an invoice uses it, so a test can stand in for the website.</summary>
public interface IInvoicePortal
{
    /// <summary>Whether this company is registered with the portal, which publishing needs.</summary>
    bool IsConfigured { get; }

    /// <summary>Publishes the invoice so the customer can view and pay it online, and emails it to <paramref name="recipientEmail"/>, or to the customer when that is null; a repeat of <paramref name="emailKey"/> sends no second email, and <paramref name="emailRepeatOnly"/> only asks whether the key's email went.</summary>
    Task<PortalPublishResponse> PublishInvoiceAsync(
        Invoice invoice,
        CompanyData companyData,
        InvoiceTemplate? template,
        string currencySymbol,
        string? recipientEmail,
        CancellationToken cancellationToken,
        string? emailKey = null,
        bool emailRepeatOnly = false);
}
