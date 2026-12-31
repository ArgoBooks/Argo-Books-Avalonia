using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.EInvoicing.Building;

/// <summary>Builds the EN 16931 model of an invoice from the invoice, the company and the customer.</summary>
public static class EInvoiceBuilder
{
    public static EInvoiceDocument FromInvoice(CompanyData data, Invoice invoice) => new()
    {
        Number = invoice.InvoiceNumber,
        IssueDate = DateOnly.FromDateTime(invoice.IssueDate),
        DueDate = DateOnly.FromDateTime(invoice.DueDate),
        Currency = invoice.OriginalCurrency,
        Totals = new EInvoiceTotals { TaxInclusive = invoice.Total, Payable = invoice.Total }
    };
}
