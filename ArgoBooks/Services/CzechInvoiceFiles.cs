using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Czech;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Czech;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Czech;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Localization;

namespace ArgoBooks.Services;

/// <summary>A Czech invoice's PDF and ISDOC file, made for download or sent by email without the payment portal.</summary>
public static class CzechInvoiceFiles
{
    public const string PdfMissingMessage = "Argo Books could not print the invoice to PDF on this computer, so it was not sent.";

    /// <summary>Whether a company's invoices go by email with their files rather than through the payment portal: a Czech company with a bank account for the customer to pay into, on Premium, which the email needs.</summary>
    public static bool SendsByEmail(CompanyData? data, bool hasPremium) =>
        hasPremium && CzechPack.IsOn(data) && CzechBankAccounts.Parse(data!.Settings.Company.Czech?.BankAccount) != null;

    /// <summary>The invoice's ISDOC file, with the rate to crowns fetched first for an invoice in another currency.</summary>
    public static async Task<IsdocResult> IsdocAsync(CompanyData data, Invoice invoice)
    {
        await IsdocWriter.WarmRateAsync(data, invoice);
        return IsdocWriter.Write(data, invoice, new EInvoiceBuildOptions { Rules = SalesTaxRulesService.Shared });
    }

    /// <summary>Prints the invoice and adds its ISDOC file as the choice says; returns the files, or why they could not be made.</summary>
    public static async Task<(InvoiceEmailFiles? Files, string? Problem)> MakeAsync(CompanyData data, Invoice invoice, InvoiceTemplate template, CzechInvoiceFile choice)
    {
        IsdocResult? isdoc = null;
        if (choice != CzechInvoiceFile.PdfOnly)
        {
            isdoc = await IsdocAsync(data, invoice);
            if (isdoc.Problem is { } problem)
                return (null, problem.Translate());
        }

        var html = new InvoiceHtmlRenderer(SalesTaxRulesService.Shared)
            .RenderInvoice(invoice, template, data, CurrencyInfo.GetSymbol(invoice.OriginalCurrency), preparedInLine: !App.HasPremiumFeatures);
        if (await InvoicePdfService.PdfAsync(html) is not { } pdf)
            return (null, PdfMissingMessage.Translate());

        var files = await Task.Run(() => IsdocPdf.Files(choice, pdf, InvoicePdfService.FileName(invoice, data), isdoc, invoice.InvoiceNumber, DateTime.UtcNow));
        return (files, null);
    }

    /// <summary>Emails the invoice to its customer with the files the choice gives; returns why it failed, and whether it may have gone anyway, or no failure once it has gone.</summary>
    public static async Task<(string? Failure, bool MayHaveSent)> EmailAsync(CompanyData data, Invoice invoice, InvoiceTemplate template, CzechInvoiceFile choice)
    {
        var (files, problem) = await MakeAsync(data, invoice, template, choice);
        if (files == null)
            return (problem, false);

        using var service = new InvoiceEmailService();
        var response = await service.SendInvoiceAsync(invoice, template, data, data.Settings.InvoiceEmail,
            CurrencyInfo.GetSymbol(invoice.OriginalCurrency), files: files);
        return response.Success ? (null, false) : (response.Message.Translate(), response.ErrorCode == "TIMEOUT");
    }
}
