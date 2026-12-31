using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Corrections;
using ArgoBooks.Core.EInvoicing.Printing;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.InvoiceTemplates;

public partial class InvoiceHtmlRenderer
{
    /// <summary>Renders an e-invoicing corrective document with the invoice's own template: the lines it changes, its totals and its country's marks.</summary>
    /// <param name="preparedInLine">True when the page is printed to a PDF on the free plan, which adds the "Prepared in Argo Books" link at its foot.</param>
    public string RenderCorrectionNote(CorrectionNote note, Invoice original, InvoiceTemplate template, CompanyData companyData,
        string currencySymbol = "$", bool preparedInLine = false)
    {
        var name = _t.Translate(DocumentName(note, companyData));
        var caps = string.IsNullOrWhiteSpace(template.HeaderText) || template.HeaderText.Where(char.IsLetter).All(char.IsUpper);
        var labels = new DocumentLabels
        {
            HeaderText = caps ? name.ToUpperInvariant() : name,
            DocumentName = name,
            NumberLabel = "Number",
            ReceiptNumberLabel = "Number",
            HidePaymentDetails = note.Kind == DocumentKind.CreditNote,
            ShowsSupplyDate = false
        };
        return Render(NoteDocument(note, original), template, companyData, currencySymbol, editable: false, labels, taxLines: null, india: null,
            preparedInLine, EInvoicePrint.ForNote(companyData, note, original, _t));
    }

    private static string DocumentName(CorrectionNote note, CompanyData data) =>
        (note.EInvoice?.Country ?? EInvoiceCountries.Of(data)) is { } country
            ? CorrectionDocuments.For(country, note.Correction ?? (note.Kind == DocumentKind.CreditNote ? CorrectionKind.CreditPart : CorrectionKind.ChargeMore)).Name
            : note.Kind == DocumentKind.CreditNote ? "Credit note" : "Debit note";

    /// <summary>The corrective document as a throwaway invoice the templates can print, holding only the lines it changes.</summary>
    public static Invoice NoteDocument(CorrectionNote note, Invoice original)
    {
        var lines = note.Lines.Where(l => l.Taxable != 0 || l.Quantity != 0).Select(line =>
        {
            var quantity = line.Quantity == 0 ? 1m : Math.Abs(line.Quantity);
            var unit = Math.Round(line.Taxable / quantity, 2, MidpointRounding.AwayFromZero);
            return new LineItem
            {
                ProductId = line.ProductId,
                Description = line.Description,
                Quantity = quantity,
                UnitPrice = unit,
                // The amount is the note's own, so a unit price rounded to the cent still prints it exactly.
                Discount = quantity * unit - line.Taxable,
                TaxCodeId = line.TaxCodeId
            };
        }).ToList();

        return new Invoice
        {
            Id = note.Id,
            InvoiceNumber = note.Number,
            CustomerId = original.CustomerId,
            IssueDate = note.Date,
            DueDate = note.Date,
            LineItems = lines,
            Subtotal = lines.Sum(l => l.Subtotal),
            TaxRate = original.TaxRate,
            TaxAmount = note.Tax,
            TaxParts = note.TaxParts.Select(p => p.Clone()).ToList(),
            PricesIncludeTax = original.PricesIncludeTax,
            Total = note.Total,
            Balance = note.Kind == DocumentKind.DebitNote ? note.Total : 0m,
            OriginalCurrency = original.OriginalCurrency,
            TemplateId = original.TemplateId,
            LogoId = original.LogoId,
            ShowDueDateProminent = false,
            Status = InvoiceStatus.Sent
        };
    }
}
