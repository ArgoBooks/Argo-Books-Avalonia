using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;

namespace ArgoBooks.ViewModels;

/// <summary>The invoice window's part in e-invoicing: issuing through the tax system, the lock on invoices it holds, and sending a fixed rejection again.</summary>
public partial class InvoiceModalsViewModel
{
    /// <summary>How long a send waits for an answer the printed invoice has to carry before the invoice is issued offline.</summary>
    internal static TimeSpan AnswerBeforePrintingWait { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Whether to tell a Croatian company that Argo doesn't fiscalise its consumer invoices yet.</summary>
    public bool ShowsCroatianNotice => ArgoBooks.Core.EInvoicing.Croatian.CroatianRelease.ShowsNotice(App.CompanyManager?.CompanyData);

    public string CroatianNotice => ArgoBooks.Core.EInvoicing.Croatian.CroatianRelease.NotFiscalised.Translate();

    // An invoice the tax system holds changes only through a corrective document.
    private static async Task<bool> RefusedAsLockedAsync(Invoice? invoice)
    {
        if (invoice == null || !EInvoiceLock.IsLocked(invoice))
            return false;
        await App.OpenCorrectiveWindowAsync(invoice);
        return true;
    }

    private static string CancelMessage(Invoice invoice)
    {
        if (invoice.EInvoice is not { } record)
            return "Cancel invoice {0}?\n\nIts number stays in your records marked cancelled, because GST invoice numbers have to run without gaps.".TranslateFormat(invoice.InvoiceNumber);

        var message = "Cancel invoice {0}?\n\nIts number stays in your records marked cancelled, because e-invoice numbers have to run without gaps.".TranslateFormat(invoice.InvoiceNumber);
        if (record.Status == EInvoiceStatus.Exported)
            message += "\n\n" + "If you already uploaded its file to {0}, make a credit note for it instead.".TranslateFormat(EInvoiceCountries.SystemName(record.Country));
        return message;
    }

    // A rejected e-invoice goes again under the date it was issued on, so the form's date doesn't move it.
    private static DateTime? KeptIssueDate(Invoice? invoice) =>
        EInvoiceLock.ReopensForEditing(invoice) ? invoice!.IssueDate : null;

    /// <summary>
    /// Checks and numbers an invoice that goes through e-invoicing, just before it is published. Returns null
    /// when it doesn't; a stopped issue has shown its problems and put the draft back as it was.
    /// </summary>
    private async Task<EInvoiceIssue?> BeginEInvoiceAsync(CompanyData companyData, Invoice invoice, Action? restoreDraft,
        bool isContinuingDraft, bool tookInvoiceNumber)
    {
        if (EInvoiceIssuer.Begin(companyData, invoice) is not { } issue)
            return null;

        if (issue.Stopped)
        {
            restoreDraft?.Invoke();
            if (isContinuingDraft)
            {
                issue.KeepProblems();
                companyData.MarkAsModified();
            }
            else if (tookInvoiceNumber)
            {
                new IdGenerator(companyData).ReleaseInvoiceNumber(invoice);
            }
            await ShowSendErrorAsync(ProblemsText(issue));
            return issue;
        }

        await App.SaveClaimedFolioAsync(issue);
        if (issue is { NeedsAnswerBeforePrinting: true, Country: EInvoiceCountry.SaudiArabia })
            await ClearWithZatcaAsync(issue);
        else if (issue.NeedsAnswerBeforePrinting)
            await issue.SendBeforePrintingAsync(AnswerBeforePrintingWait);
        issue.Attach();
        return issue;
    }

    private static string ProblemsText(EInvoiceIssue issue)
    {
        var lines = issue.Problems.Select(p =>
            "\u2022 " + EInvoiceTexts.MeaningOf(p) + (p.WhatToDo.Count > 0 ? " " + EInvoiceTexts.StepsOf(p)[0] : string.Empty));
        return "This invoice can't go to {0} yet:".TranslateFormat(EInvoiceCountries.SystemName(issue.Country)) + "\n" + string.Join("\n", lines);
    }

    // A fixed rejection may carry new amounts, so the revenue booked when it first went is taken off and booked again from it.
    private static void RebookRevenue(Invoice invoice, CompanyData companyData)
    {
        var linked = companyData.Revenues.Where(r => r.InvoiceId == invoice.Id).ToList();
        RemoveAutoCreatedRevenue(invoice, companyData);
        UsdConversion.Restore(companyData, [.. linked.Where(r => !companyData.Revenues.Contains(r)).Select(UsdConversion.KeyOf)], []);
        InvoiceSendService.LinkInvoiceToRevenue(invoice, companyData);
        InvoiceSendService.BookRevenue(invoice, companyData);
    }

    /// <summary>Sends a fixed rejection to the tax system again when it is saved, under the same number and date.</summary>
    private static async Task ResendFixedAsync(Invoice invoice, CompanyData companyData)
    {
        if (!EInvoiceLock.ReopensForEditing(invoice))
            return;

        RebookRevenue(invoice, companyData);
        var issue = EInvoiceIssuer.Resubmit(companyData, invoice);
        companyData.MarkAsModified();
        if (issue is { Stopped: true })
            await App.ShowWarningDialogAsync("Invoice not sent".Translate(), ProblemsText(issue));
    }
}
