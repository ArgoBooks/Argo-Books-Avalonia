using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Pakistan;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Pakistan;

/// <summary>One row of Annex-C, "Domestic Sales Invoices", as IRIS loads it from an invoice line posted to FBR.</summary>
public sealed record FbrAnnexCRow(
    int Number,
    string BuyerId,
    string BuyerName,
    FbrBuyerType BuyerType,
    string FromProvince,
    string ToProvince,
    string SaleType,
    string InvoiceType,
    string InvoiceNumber,
    DateTime Date,
    string Description,
    string HsCode,
    decimal Rate,
    decimal Quantity,
    string Unit,
    decimal Value,
    decimal SalesTax,
    decimal Withheld,
    decimal FurtherTax);

/// <summary>The month's Annex-C and its totals, which are rows 9, 15, 16 and 23a of the return.</summary>
public sealed record FbrAnnexC(DateTime Start, DateTime End, IReadOnlyList<FbrAnnexCRow> Rows, int NotPosted)
{
    public decimal Value => Rows.Sum(r => r.Value);
    public decimal SalesTax => Rows.Sum(r => r.SalesTax);
    public decimal Withheld => Rows.Sum(r => r.Withheld);
    public decimal FurtherTax => Rows.Sum(r => r.FurtherTax);

    /// <summary>
    /// The rows for the month's invoices FBR accepted in production, with the charges on top that FBR takes as sale invoices of their own.
    /// NotPosted counts the month's invoices still waiting for FBR or refused, and those only posted to the sandbox.
    /// </summary>
    public static FbrAnnexC For(CompanyData data, DateTime start, DateTime end)
    {
        var company = FbrDigitalInvoicing.SettingsOf(data);
        var from = company?.Province ?? string.Empty;
        bool InMonth(DateTime day) => day.Date >= start && day.Date <= end;
        var documents = data.Invoices
            .Where(i => InMonth(i.IssueDate) && i.EInvoice != null)
            .Select(i => new Posting(i, null, i.EInvoice!, i.IssueDate, i.InvoiceNumber))
            .Concat(CorrectionNotes.All(data)
                .Where(n => n.Kind == DocumentKind.DebitNote && InMonth(n.Date) && n.EInvoice is { Country: EInvoiceCountry.Pakistan })
                .Select(n => data.GetInvoice(n.InvoiceId) is { } invoice ? new Posting(invoice, n, n.EInvoice!, n.Date, n.Number) : null)
                .OfType<Posting>())
            .OrderBy(d => d.Date).ThenBy(d => d.Number)
            .ToList();

        List<FbrAnnexCRow> rows = [];
        foreach (var (invoice, note, record, date, number) in documents.Where(d => Counts(d.Record) && d.Record.Ids.FbrCancelledInIrisAt == null))
        {
            var customer = data.GetCustomer(invoice.CustomerId);
            var buyer = FbrDigitalInvoicing.BuyerTypeOf(invoice, customer);
            var buyerId = customer?.TaxNumber ?? string.Empty;
            var buyerName = customer == null ? string.Empty : string.IsNullOrWhiteSpace(customer.CompanyName) ? customer.Name : customer.CompanyName!;
            var to = invoice.Pakistan?.BuyerProvince ?? customer?.Pakistan?.Province ?? from;
            var lines = note == null ? FbrDigitalInvoicing.Lines(invoice, buyer) : FbrDigitalInvoicing.Lines(invoice, buyer, FbrDigitalInvoicing.NoteLines(note, invoice));
            foreach (var line in lines)
            {
                rows.Add(new FbrAnnexCRow(rows.Count + 1, buyerId, buyerName, buyer, from, to,
                    invoice.Pakistan?.SaleType ?? FbrDigitalInvoicing.StandardSaleType, FbrDigitalInvoicing.SaleInvoiceType,
                    record.Ids.FbrInvoiceNumber ?? number, date, line.Item.Description,
                    line.Item.HsnCode ?? string.Empty, line.Rate, line.Item.Quantity, line.Item.Unit,
                    line.Value, line.SalesTax, line.Withheld, line.FurtherTax));
            }
        }

        var notPosted = documents.Count(d => d.Record.Status is EInvoiceStatus.WaitingToSend or EInvoiceStatus.Sending or EInvoiceStatus.Rejected
                                             || d.Record is { Status: EInvoiceStatus.Accepted, Environment: EInvoiceEnvironment.Test });
        return new FbrAnnexC(start, end, rows, notPosted);
    }

    /// <summary>Whether FBR has the document for sales tax: accepted in production, as a sandbox post never counts.</summary>
    public static bool Counts(EInvoiceRecord record) => record is { Status: EInvoiceStatus.Accepted, Environment: EInvoiceEnvironment.Production };

    private sealed record Posting(Invoice Invoice, CorrectionNote? Note, EInvoiceRecord Record, DateTime Date, string Number);
}

/// <summary>One debit note of Annex-I as IRIS loads it: the note and the posted invoice it takes value off.</summary>
public sealed record FbrAnnexIRow(
    string NoteNumber,
    string FbrNumber,
    string OriginalFbrNumber,
    DateTime Date,
    string BuyerName,
    string Reason,
    decimal Value,
    decimal SalesTax,
    decimal FurtherTax);

/// <summary>The month's Annex-I, debit and credit notes, from the debit notes FBR accepted.</summary>
public sealed record FbrAnnexI(IReadOnlyList<FbrAnnexIRow> Rows)
{
    public decimal Value => Rows.Sum(r => r.Value);
    public decimal SalesTax => Rows.Sum(r => r.SalesTax);
    public decimal FurtherTax => Rows.Sum(r => r.FurtherTax);

    public static FbrAnnexI For(CompanyData data, DateTime start, DateTime end)
    {
        List<FbrAnnexIRow> rows = [];
        foreach (var note in CorrectionNotes.All(data)
                     .Where(n => n.Date.Date >= start && n.Date.Date <= end && n.Kind != DocumentKind.DebitNote
                                 && n.EInvoice is { Country: EInvoiceCountry.Pakistan } record && FbrAnnexC.Counts(record))
                     .OrderBy(n => n.Date).ThenBy(n => n.Number))
        {
            if (data.GetInvoice(note.InvoiceId) is not { } invoice)
                continue;
            var customer = data.GetCustomer(invoice.CustomerId);
            var lines = FbrDigitalInvoicing.Lines(invoice, FbrDigitalInvoicing.BuyerTypeOf(invoice, customer), FbrDigitalInvoicing.NoteLines(note, invoice));
            var name = customer == null ? string.Empty : string.IsNullOrWhiteSpace(customer.CompanyName) ? customer.Name : customer.CompanyName!;
            rows.Add(new FbrAnnexIRow(note.Number, note.EInvoice!.Ids.FbrInvoiceNumber ?? string.Empty,
                note.OriginalSystemId ?? invoice.EInvoice?.Ids.FbrInvoiceNumber ?? string.Empty, note.Date, name, note.FbrReason ?? "Others",
                lines.Sum(l => l.Value), lines.Sum(l => l.SalesTax), lines.Sum(l => l.FurtherTax)));
        }
        return new FbrAnnexI(rows);
    }
}
