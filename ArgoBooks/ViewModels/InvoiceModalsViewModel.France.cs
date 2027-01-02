using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.French;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.ViewModels;

/// <summary>The invoice window's part in French e-invoicing: the Send window every invoice of a French business passes through.</summary>
public partial class InvoiceModalsViewModel
{
    // What the owner chose in the Send window, carried onto the invoice being sent.
    private (FrenchOperationCategory? Category, FrenchDeliveryAddress? Delivery)? _frenchSend;

    /// <summary>
    /// Shows the Send window in place of the usual confirmation when the company e-invoices in France. Returns null when it doesn't,
    /// so the usual confirmation asks instead.
    /// </summary>
    private async Task<bool?> ConfirmFrenchSendAsync(CompanyData companyData)
    {
        _frenchSend = null;
        var issueDate = (ModalIssueDate ?? DateTimeOffset.Now).DateTime;
        if (EInvoiceIssuer.CountryFor(companyData, issueDate) != EInvoiceCountry.France || App.FrenchSendModalViewModel is not { } window)
            return null;

        var invoice = FormInvoice();
        var editing = string.IsNullOrEmpty(_editingInvoiceId) ? null : companyData.GetInvoice(_editingInvoiceId);
        invoice.EInvoiceDetails = Copy(editing?.EInvoiceDetails);
        IsNestedModalOpen = true;
        try
        {
            if (!await window.ConfirmAsync(invoice))
                return false;
        }
        finally
        {
            IsNestedModalOpen = false;
        }
        _frenchSend = (invoice.EInvoiceDetails?.FranceCategory, invoice.EInvoiceDetails?.FranceDelivery);
        return true;
    }

    private void ApplyFranceTo(Invoice invoice)
    {
        if (_frenchSend is not { } chosen)
            return;
        // A fresh copy, so an undo that put the old details object back still holds the old choices.
        var details = Copy(invoice.EInvoiceDetails) ?? new InvoiceEInvoiceDetails();
        details.FranceCategory = chosen.Category;
        details.FranceDelivery = chosen.Delivery;
        invoice.EInvoiceDetails = details;
    }

    private static InvoiceEInvoiceDetails? Copy(InvoiceEInvoiceDetails? details) =>
        details == null ? null : JsonSerializer.Deserialize<InvoiceEInvoiceDetails>(JsonSerializer.Serialize(details));
}
