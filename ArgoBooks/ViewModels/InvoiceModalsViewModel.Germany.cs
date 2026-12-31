using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.German;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Localization;

namespace ArgoBooks.ViewModels;

/// <summary>The invoice window's part in German e-invoicing: the warning on PDF only, and the saved e-invoice after sending.</summary>
public partial class InvoiceModalsViewModel
{
    // A German business has to get an e-invoice from the company's date on, so sending it a plain PDF asks first.
    private async Task<bool> ConfirmGermanPdfOnlyAsync(CompanyData companyData, Customer customer)
    {
        var editing = string.IsNullOrEmpty(_editingInvoiceId) ? null : companyData.GetInvoice(_editingInvoiceId);
        var issueDate = (ModalIssueDate ?? DateTimeOffset.Now).DateTime;
        if (EInvoiceIssuer.CountryFor(companyData, issueDate) != EInvoiceCountry.Germany)
            return true;

        var chosen = editing?.EInvoiceDetails?.GermanFormat ?? customer.EInvoicing?.GermanFormat
            ?? GermanFormats.DefaultFor(companyData, customer, Total, SelectedCurrencyCode);
        if (!GermanDuty.WarnsOnPdfOnly(companyData, customer, issueDate, Total, SelectedCurrencyCode, chosen) || App.ConfirmationDialog is not { } dialog)
            return true;

        IsNestedModalOpen = true;
        try
        {
            var result = await dialog.ShowAsync(new ConfirmationDialogOptions
            {
                Title = GermanDuty.WarningTitle.Translate(),
                Icon = DialogIcon.Warning,
                Message = GermanDuty.WarningText.TranslateFormat(customer.Name, GermanDuty.DutyFrom(companyData).ToString(DateFormats.Short)),
                PrimaryButtonText = "Send as PDF anyway".Translate(),
                CancelButtonText = "Go back".Translate()
            });
            return result == ConfirmationResult.Primary;
        }
        finally
        {
            IsNestedModalOpen = false;
        }
    }

    // The saved e-invoice is shown at once, since the owner sends a German e-invoice to the customer themselves.
    private static void ShowGermanEInvoice(Invoice invoice)
    {
        if (invoice.EInvoice is { Country: EInvoiceCountry.Germany, Status: EInvoiceStatus.Accepted, File: not null })
            App.GermanEInvoiceModalViewModel?.Open(invoice);
    }
}
