using System.Net;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Philippines;

namespace ArgoBooks.Core.Services.Philippines;

/// <summary>The seller's registered address and VAT REG TIN under its name at the top of the invoice, for the layouts that print them only at the foot.</summary>
public static class BirInvoiceSeller
{
    private const string NameSlot = "data-logo-slot=\"1\"";

    public static string AddTo(string page, InvoiceTemplate template, CompanyData data)
    {
        if (template.BaseTemplate is not (InvoiceTemplateType.Professional or InvoiceTemplateType.Modern))
            return page;
        int slot = page.IndexOf(NameSlot, StringComparison.Ordinal);
        int end = slot < 0 ? -1 : page.IndexOf("</span>", slot, StringComparison.Ordinal);
        if (end < 0)
            return page;

        var company = data.Settings.Company;
        CompanyPhilippines ph = company.Philippines ?? new CompanyPhilippines();
        List<string> lines = [];
        if (!string.IsNullOrWhiteSpace(company.Address))
            lines.Add(WebUtility.HtmlEncode(company.Address.Trim()));
        string city = string.Join(" ", new[] { company.City, company.PostalCode }.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));
        if (city.Length > 0)
            lines.Add(WebUtility.HtmlEncode(city));
        lines.Add($"{(ph.VatRegistered ? "VAT REG TIN" : "NON-VAT REG TIN")}: {BirBooks.FormatTin(ph.Tin, ph.BranchCode)}");

        // Professional prints the name in white on its colour band, so the lines under it follow.
        string color = template.BaseTemplate == InvoiceTemplateType.Professional ? "#ffffff" : template.TextColor;
        string block = $"<div data-bir-seller=\"1\" style=\"margin-top: 8px; font-size: 12px; line-height: 1.5; color: {color};\">{string.Join("<br>", lines)}</div>";
        return page.Insert(end + "</span>".Length, block);
    }
}
