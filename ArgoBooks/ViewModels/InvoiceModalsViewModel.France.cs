using System.Globalization;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.French;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Localization;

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

    /// <summary>
    /// Warns before an invoice is changed, cancelled or deleted when its days already went to the tax administration in e-reporting,
    /// since the figures sent stay as they were. Returns false when the owner goes back.
    /// </summary>
    private async Task<bool> ConfirmFrenchReportedAsync(CompanyData? data, Invoice? invoice, DateTime? newDate, bool removing)
    {
        if (data == null || invoice is null or { Status: InvoiceStatus.Draft } || App.ConfirmationDialog is not { } dialog
            || EInvoiceIssuer.CountryFor(data, invoice.IssueDate) != EInvoiceCountry.France || FranceModule.Settings(data) is not { } settings)
            return true;
        var period = new[] { invoice.IssueDate, newDate ?? invoice.IssueDate }
            .Select(day => FrenchReports.ReportedPeriod(settings, DateOnly.FromDateTime(day))).FirstOrDefault(p => p != null);
        if (period == null || !FrenchEReporting.IsInSales(data, invoice))
            return true;

        IsNestedModalOpen = true;
        try
        {
            var result = await dialog.ShowAsync(new ConfirmationDialogOptions
            {
                Title = "Already in your e-reporting".Translate(),
                Icon = DialogIcon.Warning,
                Message = "Invoice {0} is in your sales from {1} to {2}, which already went to the tax administration. Changing it here doesn't change what was sent, so ask your accountant how to correct that period."
                    .TranslateFormat(invoice.InvoiceNumber, period.From.ToString(DateFormats.Short, CultureInfo.CurrentCulture), period.To.ToString(DateFormats.Short, CultureInfo.CurrentCulture)),
                PrimaryButtonText = removing ? "Continue anyway".Translate() : "Save anyway".Translate(),
                CancelButtonText = "Go back".Translate()
            });
            return result == ConfirmationResult.Primary;
        }
        finally
        {
            IsNestedModalOpen = false;
        }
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
