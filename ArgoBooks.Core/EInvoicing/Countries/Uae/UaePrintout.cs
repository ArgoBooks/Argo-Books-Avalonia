using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Printing;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.EInvoicing.Emirati;

/// <summary>
/// Lays out the tax invoice a UAE buyer gets when it isn't on the e-invoicing system yet: English, with the legal name
/// in Arabic as the FTA holds it, and the e-invoice's UUID so both copies can be matched.
/// </summary>
public static class UaePrintout
{
    public static GulfPrintout Invoice(CompanyData data, Invoice invoice)
    {
        var company = data.Settings.Company;
        var identity = company.EInvoicing ?? new();
        var uae = data.Settings.EInvoicing?.Uae;
        var customer = data.GetCustomer(invoice.CustomerId);
        var buyer = customer?.EInvoicing ?? new();
        var lines = invoice.LineItems.Select(l =>
        {
            var vat = Math.Round(l.Subtotal * l.TaxRate, 2, MidpointRounding.AwayFromZero);
            return new GulfLine(l.Description, null, l.Quantity, l.UnitPrice, l.Subtotal, l.TaxRate * 100m, vat);
        }).ToList();
        var net = lines.Sum(l => l.Taxable);
        var vatTotal = lines.Sum(l => l.Vat);
        var rate = lines.Select(l => l.Rate).Distinct().Count() == 1 ? lines[0].Rate : (decimal?)null;

        return new GulfPrintout
        {
            Title = "Tax Invoice",
            Seller = new GulfParty("Supplier", null, uae?.LegalNameEnglish ?? company.Name, uae?.LegalNameArabic ?? identity.NameArabic,
            [
                new("TRN", null, EInvoiceSettingsDraft.HomeRegistration(data)?.Number ?? string.Empty),
                new("Trade licence", null, Licence(identity.LegalRegistrationId, uae?.IssuingAuthority)),
                new("Address", null, company.Address ?? string.Empty),
                new("Emirate", null, UaeFacts.EmirateName(uae?.Emirate))
            ]),
            Buyer = new GulfParty("Customer", null, customer?.CompanyName ?? customer?.Name ?? string.Empty, null,
            [
                new("TRN", null, customer?.TaxNumber ?? string.Empty),
                new("Trade licence", null, Licence(buyer.LegalId, buyer.UaeIssuingAuthority)),
                new("Address", null, customer?.Address.Street ?? string.Empty),
                new("Emirate", null, UaeFacts.EmirateName(buyer.Emirate))
            ]),
            Details =
            [
                new("Invoice number", null, invoice.InvoiceNumber),
                new("Invoice date", null, Day(invoice.IssueDate)),
                new("Date of supply", null, Day(invoice.SupplyDate ?? invoice.IssueDate)),
                new("Due date", null, Day(invoice.DueDate)),
                new("Pay to IBAN", null, identity.Iban ?? string.Empty),
                new("Currency", null, invoice.OriginalCurrency)
            ],
            Lines = lines,
            Currency = invoice.OriginalCurrency,
            Totals =
            [
                new("Total excluding VAT", null, net),
                new(rate is { } r ? $"VAT {r.ToString("0.##", CultureInfo.InvariantCulture)}%" : "VAT", null, vatTotal),
                new("Total including VAT", null, net + vatTotal, Strong: true)
            ],
            Footer = invoice.EInvoice?.Ids.Uuid is { } uuid
                ? [new GulfField("E-invoice UUID", null, uuid), new GulfField("Reported to the Federal Tax Authority through", null, UaeFacts.Provider(uae?.Provider ?? UaeProvider.ACube).LegalName)]
                : []
        };
    }

    private static string Licence(string? number, string? authority) =>
        string.IsNullOrWhiteSpace(authority) ? number ?? string.Empty : $"{number}, {authority}";

    private static string Day(DateTime day) => day.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
}
