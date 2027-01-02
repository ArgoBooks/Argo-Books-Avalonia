using System.Diagnostics;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Saudi;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Platform;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The invoice window's part in ZATCA's clearance: a Saudi tax invoice reaches the buyer once ZATCA clears it, or when the owner chooses to share it.</summary>
public partial class InvoiceModalsViewModel
{
    /// <summary>How long a Saudi tax invoice keeps trying for ZATCA's clearance before the owner is asked whether to share it.</summary>
    internal static TimeSpan ZatcaClearanceWait { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>How long one try waits for ZATCA's answer.</summary>
    internal static TimeSpan ZatcaTryWait { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>The pause between tries.</summary>
    internal static TimeSpan ZatcaTryPause { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>A line under the spinner while the send waits on the tax system, or null.</summary>
    [ObservableProperty]
    private string? _sendingNote;

    private async Task ClearWithZatcaAsync(EInvoiceIssue issue)
    {
        SendingNote = "Waiting for ZATCA to clear it. Argo keeps trying for up to {0} minutes.".TranslateFormat((int)ZatcaClearanceWait.TotalMinutes);
        try
        {
            var waited = Stopwatch.StartNew();
            while (!await issue.TryAnswerBeforePrintingAsync(ZatcaTryWait))
            {
                if (waited.Elapsed < ZatcaClearanceWait)
                {
                    await Task.Delay(ZatcaTryPause);
                    continue;
                }
                if (await ShareUnclearedAsync())
                {
                    issue.IssueOffline();
                    return;
                }
                waited.Restart();
            }
        }
        finally
        {
            SendingNote = null;
        }
    }

    // The owner decides, since ZATCA lets a tax invoice go uncleared only when its systems fail and the failure is reported.
    private static async Task<bool> ShareUnclearedAsync()
    {
        if (App.ConfirmationDialog is not { } dialog)
            return true;
        while (true)
        {
            var answer = await dialog.ShowAsync(new ConfirmationDialogOptions
            {
                Title = "ZATCA hasn't cleared this invoice".Translate(),
                Icon = DialogIcon.Warning,
                Message = ("ZATCA hasn't answered for {0} minutes. A tax invoice normally reaches your customer only once ZATCA clears it. "
                           + "If ZATCA's systems are down, report it on ZATCA's failure notice form, then share the invoice now. "
                           + "Argo keeps sending it to ZATCA until it is cleared.").TranslateFormat((int)ZatcaClearanceWait.TotalMinutes),
                PrimaryButtonText = "Share it now".Translate(),
                SecondaryButtonText = "Open the failure notice form".Translate(),
                CancelButtonText = "Keep trying".Translate(),
                CloseOnBackdropClick = false
            });
            if (answer != ConfirmationResult.Secondary)
                return answer == ConfirmationResult.Primary;
            UrlHelper.SafeOpenUrl(ZatcaFacts.FailureNoticeUrl);
        }
    }

    /// <summary>
    /// Keeps a tax invoice ZATCA rejected from the buyer: it keeps its number and its place in the chain,
    /// stays a draft and opens with ZATCA's problems to fix. False for any other invoice.
    /// </summary>
    private async Task<bool> KeepRejectedByZatcaAsync(EInvoiceIssue? issue, CompanyData companyData, Invoice invoice, bool isContinuingDraft)
    {
        if (issue is not { Country: EInvoiceCountry.SaudiArabia, NeedsAnswerBeforePrinting: true, Record.Status: EInvoiceStatus.Rejected })
            return false;

        issue.Complete();
        invoice.Status = InvoiceStatus.Draft;
        invoice.UpdatedAt = DateTime.UtcNow;
        if (!isContinuingDraft)
            companyData.Invoices.Add(invoice);
        _unansweredSend = null;
        LastSavedInvoiceId = invoice.Id;
        InvoiceSaved?.Invoke(this, EventArgs.Empty);

        if (App.CompanyManager != null)
        {
            App.SuppressNextSavedFeedback();
            try { await App.CompanyManager.SaveCompanyAsync(); }
            catch (Exception ex) { App.ReportInvoiceSaveFailure(ex); }
        }

        CloseCreateEditModal();
        App.EInvoiceDetailsModalViewModel?.Open(companyData, invoice);
        return true;
    }
}
