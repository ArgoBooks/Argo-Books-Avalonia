using System.Globalization;
using System.Net;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Philippines;

/// <summary>What a Philippine CAS invoice adds to the template: the title, the VAT REG TIN, the buyer's TIN, the VAT breakdown, the withholding tax line and the Acknowledgement Certificate footer.</summary>
public static class BirInvoiceHtml
{
    public const string Title = "SERVICE INVOICE";

    private static readonly HashSet<string> FactoryHeadings = new(StringComparer.Ordinal) { "INVOICE", "Invoice", "SALES RECEIPT" };

    private static string Peso(decimal amount) => "\u20b1" + amount.ToString("#,##0.00", CultureInfo.InvariantCulture);

    /// <summary>The invoice's share before VAT that carries VAT, or zero when it carries none.</summary>
    public static decimal VatableSales(Invoice invoice) => invoice.TaxAmount != 0 ? invoice.Total - invoice.TaxAmount : 0m;

    public static void AddTo(Dictionary<string, object?> context, Invoice invoice, InvoiceTemplate template, Customer? customer, CompanyData data)
    {
        CompanyPhilippines ph = data.Settings.Company.Philippines ?? new CompanyPhilippines();
        if (FactoryHeadings.Contains(template.HeaderText.Trim()))
            context["HeaderText"] = Title;
        context["CompanyTaxNumbers"] = $"{(ph.VatRegistered ? "VAT REG TIN" : "NON-VAT REG TIN")}: {BirBooks.FormatTin(ph.Tin, ph.BranchCode)}";
        context["ShowCompanyAddress"] = !string.IsNullOrWhiteSpace(data.Settings.Company.Address);
        if (!string.IsNullOrWhiteSpace(customer?.TaxNumber))
            context["CustomerTaxNumberLine"] = "TIN: " + BirBooks.FormatTin(customer.TaxNumber);

        decimal vatable = VatableSales(invoice);
        decimal exempt = invoice.TaxAmount == 0 ? invoice.Total : 0m;
        string cell = $"padding: 3px 14px 3px 0; font-size: 12px; color: {template.TextColor};";
        context["TaxDetailsHtml"] =
            $"<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin-top: 4px;\"><tr>" +
            $"<td style=\"{cell}\">VATable Sales <b>{Peso(vatable)}</b></td>" +
            $"<td style=\"{cell}\">VAT <b>{Peso(invoice.TaxAmount)}</b></td>" +
            $"<td style=\"{cell}\">Zero-Rated Sales <b>{Peso(0m)}</b></td>" +
            $"<td style=\"{cell}\">VAT-Exempt Sales <b>{Peso(exempt)}</b></td></tr></table>";
        context["ShowTaxNotes"] = true;
        context["WordSubtotal"] = "VATable Sales";
        context["ShowTotal"] = true;
        context["WordTotal"] = "Total Amount (VAT Inclusive)";
        context["WordTotalUpper"] = "TOTAL AMOUNT (VAT INCLUSIVE)";
        context["WordAmountToPay"] = "Amount Due";
        context["WordAmountToPayUpper"] = "AMOUNT DUE";

        decimal withheld = BirBooks.WithheldOn(data, invoice);
        if (withheld > 0)
            context["AmountToPay"] = Peso(Math.Max(0m, invoice.Balance - withheld));

        string footer = ph.Cas is { AcNumber.Length: > 0 } cas
            ? $"Acknowledgement Certificate No.: {WebUtility.HtmlEncode(cas.AcNumber)} &nbsp;&middot;&nbsp; Date Issued: {cas.AcIssuedOn?.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture)}" +
              $"<br>Series Range: {WebUtility.HtmlEncode(cas.SeriesFrom)} to {WebUtility.HtmlEncode(cas.SeriesTo)}"
            : string.Empty;
        context["ShowEInvoiceMarks"] = footer.Length > 0;
        context["EInvoiceMarksHtml"] =
            $"<div style=\"border-top: 1px solid #d0d0d0; padding-top: 10px; font-size: 11px; line-height: 1.6; color: {template.TextColor}; text-align: center;\">{footer}</div>";
    }

    /// <summary>Puts the withholding tax line between the total and the amount due, as RMC 112-2026 asks, in the template's own row style.</summary>
    public static string AddWithholdingLine(string page, Invoice invoice, CompanyData data, InvoiceTemplate template)
    {
        decimal withheld = BirBooks.WithheldOn(data, invoice);
        if (withheld <= 0)
            return page;

        int due = page.IndexOf("data-out=\"amountToPay\"", StringComparison.Ordinal);
        int row = due < 0 ? -1 : page.LastIndexOf("<tr", due, StringComparison.Ordinal);
        if (row < 0 || due - row > 800)
            return page;

        decimal rate = BirBooks.WithholdingRate(data, invoice.CustomerId) * 100m;
        string style = $"padding: {PaddingOf(page, row, due)}; font-size: 14px; color: {template.TextColor};";
        string line = $"<tr><td style=\"{style}\">Less: Withholding Tax ({rate.ToString("0.##", CultureInfo.InvariantCulture)}%)</td>" +
                      $"<td style=\"{style} text-align: right;\">({Peso(withheld)})</td></tr>";
        return page.Insert(row, line);
    }

    /// <summary>The padding of the amount due row's cells, so the line lines up with it in every template.</summary>
    private static string PaddingOf(string page, int row, int due)
    {
        int start = page.IndexOf("padding:", row, due - row, StringComparison.Ordinal);
        int end = start < 0 ? -1 : page.IndexOf(';', start);
        return end < 0 || end > due ? "8px 0" : page[(start + "padding:".Length)..end].Trim();
    }
}
