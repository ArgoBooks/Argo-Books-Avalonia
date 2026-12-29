using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.India;
using ArgoBooks.ViewModels;

namespace ArgoBooks.IndiaScreens;

/// <summary>
/// The sample shop's numbered documents up to December 2026, for the Document numbers window (S6): invoices
/// INV/26-27/0398 to 0461, credit note CN/26-27/0009, and self-invoices and payment vouchers 0010 and 0011.
/// The session's own company holds the Canadian sample's invoices, whose numbers are not the design's.
/// </summary>
internal static class SampleDocumentNumbers
{
    public static CompanyData Company()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "India";
        for (var n = 398; n <= 461; n++)
            Add(data, IndiaDocumentKind.TaxInvoice, "INV", n);
        Add(data, IndiaDocumentKind.CreditNote, "CN", 9);
        foreach (var n in new[] { 10, 11 })
        {
            Add(data, IndiaDocumentKind.SelfInvoice, "SI", n);
            Add(data, IndiaDocumentKind.PaymentVoucher, "PV", n);
        }
        return data;
    }

    private static void Add(CompanyData data, IndiaDocumentKind kind, string prefix, int number)
    {
        var printed = DocumentNumbering.Format(prefix + "/{FY}/{0000}", 2026, number);
        var cancelled = printed == IndiaSampleViewModel.CancelledInvoice;
        data.Invoices.Add(new Invoice
        {
            Id = printed,
            InvoiceNumber = printed,
            IssueDate = new DateTime(2026, 12, 20),
            Status = cancelled ? InvoiceStatus.Cancelled : InvoiceStatus.Sent,
            Series = new SeriesNumber { Kind = kind, Year = 2026, Number = number }
        });
    }
}
