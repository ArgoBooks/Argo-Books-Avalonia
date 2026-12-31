using System.Globalization;
using System.Net;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.InvoiceTemplates;

namespace ArgoBooks.Core.Services.Czech;

/// <summary>What a Czech invoice adds to the template: the IČO and DIČ, the register entry, the line for a business that is not a VAT payer, and the QR Platba code.</summary>
public static class CzechInvoiceHtml
{
    /// <summary>Fills the template's tax number, note and payment slots with a Czech business's particulars.</summary>
    public static void AddTo(Dictionary<string, object?> context, Invoice invoice, InvoiceTemplate template, Customer? customer, CompanyData data,
        DocumentLabels labels, ITranslationProvider t)
    {
        var czech = data.Settings.Company.Czech;
        var dic = CzechIds.Dic(data);
        var numbers = new List<string>();
        if (CzechIds.CleanIco(czech?.Ico) is { Length: 8 } ico)
            numbers.Add("IČO: " + ico);
        if (dic != null)
            numbers.Add("DIČ: " + dic);
        context["CompanyTaxNumbers"] = numbers.Count > 0 ? string.Join(" \u2022 ", numbers) : null;

        if (CustomerLine(customer) is { } customerLine)
            context["CustomerTaxNumberLine"] = customerLine;

        var notes = new List<string>();
        if (!string.IsNullOrWhiteSpace(czech?.RegisterEntry))
            notes.Add(czech.RegisterEntry.Trim());
        if (dic == null)
            notes.Add(CzechIds.NotVatPayerLine);
        if (context["TaxNotes"] is List<Dictionary<string, object?>> taxNotes)
        {
            taxNotes.InsertRange(0, notes.Select(n => new Dictionary<string, object?> { ["NoteText"] = n }));
            context["ShowTaxNotes"] = taxNotes.Count > 0 || context["ShowTaxNotes"] is true;
        }

        if (labels.HidePaymentDetails || PaymentHtml(invoice, template, data, t) is not { } payment)
            return;
        var marks = context["EInvoiceMarksHtml"] as string;
        context["EInvoiceMarksHtml"] = (marks ?? "") + payment;
        context["ShowEInvoiceMarks"] = true;
    }

    /// <summary>The customer's IČO and DIČ as a Czech invoice prints them, or null when the customer has no IČO.</summary>
    public static string? CustomerLine(Customer? customer)
    {
        if (CzechIds.CleanIco(customer?.EInvoicing?.LegalId) is not { Length: 8 } ico)
            return null;
        return string.IsNullOrWhiteSpace(customer!.TaxNumber) ? "IČO: " + ico : $"IČO: {ico} \u2022 DIČ: {customer.TaxNumber.Trim()}";
    }

    /// <summary>The bank details and QR Platba code for what is still owed, or null when the invoice is not in crowns, nothing is owed or no account is set.</summary>
    public static string? PaymentHtml(Invoice invoice, InvoiceTemplate template, CompanyData data, ITranslationProvider t)
    {
        if (CzechBankAccounts.Parse(data.Settings.Company.Czech?.BankAccount) is not { } account
            || !string.Equals(invoice.OriginalCurrency, "CZK", StringComparison.OrdinalIgnoreCase) || invoice.Balance <= 0)
            return null;

        static string E(string text) => WebUtility.HtmlEncode(text);
        var iban = CzechBankAccounts.Iban(account);
        var symbol = QrPlatba.VariableSymbol(invoice.InvoiceNumber);
        var color = E(template.TextColor);
        var rows = new List<(string Label, string Value)>
        {
            (t.Translate("Bank account"), account.ToString()),
            ("IBAN", CzechBankAccounts.Grouped(iban))
        };
        if (symbol != null)
            rows.Add((t.Translate("Variable symbol"), symbol));
        rows.Add((t.Translate("Amount to pay"), invoice.Balance.ToString("N2", CultureInfo.InvariantCulture) + " CZK"));

        var s = new StringBuilder();
        s.Append("<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"border-collapse: collapse; margin-top: 4px;\"><tr>");
        if (template.ShowQrPlatba)
        {
            var spayd = QrPlatba.Spayd(iban, invoice.Balance, symbol, invoice.DueDate, "Faktura " + invoice.InvoiceNumber);
            s.Append("<td style=\"vertical-align: top; padding-right: 16px; text-align: center;\">");
            s.Append($"<div style=\"border: 1px solid {color}; border-radius: 4px; padding: 5px 5px 3px 5px; background-color: #ffffff;\">");
            s.Append($"<img src=\"{IndiaInvoiceHtml.QrDataUri(spayd)}\" alt=\"QR Platba\" width=\"108\" height=\"108\" style=\"display: block;\">");
            s.Append($"<div style=\"font-size: 11px; font-weight: 700; color: #111827; letter-spacing: 0.3px; padding-top: 2px;\">{E(QrPlatba.Caption)}</div></div></td>");
        }
        s.Append("<td style=\"vertical-align: top;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"border-collapse: collapse;\">");
        foreach (var (label, value) in rows)
            s.Append($"<tr><td style=\"padding: 2px 14px 2px 0; font-size: 12px; color: {color}; opacity: 0.75; white-space: nowrap;\">{E(label)}</td><td style=\"padding: 2px 0; font-size: 12px; font-weight: 600; color: {color}; white-space: nowrap;\">{E(value)}</td></tr>");
        s.Append("</table></td></tr></table>");
        return s.ToString();
    }
}
