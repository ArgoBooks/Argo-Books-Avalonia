using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.EInvoicing.Chilean;

public sealed record ChilePrintLine(string Description, decimal Quantity, string? Unit, decimal UnitPrice, decimal Amount);

public sealed record ChilePrintReference(string TypeName, string Folio, DateTime? Date, string? Reason);

/// <summary>Everything the printed copy of a DTE shows, read from the invoice or note, the company's SII details and SimpleAPI's timbre.</summary>
public sealed class ChileanPrintout
{
    public int DteType { get; init; }
    public int Folio { get; init; }
    public DateTime IssueDate { get; init; }
    public DateTime? DueDate { get; init; }
    public int PaymentForm { get; init; } = 1;

    public string SellerName { get; private set; } = string.Empty;
    public string SellerRut { get; private set; } = string.Empty;
    public string SellerGiro { get; private set; } = string.Empty;
    public List<string> SellerLines { get; private set; } = [];
    public string SiiUnit { get; private set; } = string.Empty;
    public int ResolutionNumber { get; private set; }
    public int ResolutionYear { get; private set; }

    public string BuyerName { get; init; } = string.Empty;
    public string? BuyerRut { get; init; }
    public string? BuyerGiro { get; init; }
    public string? BuyerAddress { get; init; }
    public string? BuyerComuna { get; init; }
    public string? BuyerCity { get; init; }

    public List<ChilePrintLine> Lines { get; init; } = [];
    public List<ChilePrintReference> References { get; init; } = [];
    public decimal Neto { get; init; }
    public decimal Exento { get; init; }
    public decimal Iva { get; init; }
    public decimal Total { get; init; }
    public byte[]? Timbre { get; init; }
    public string? Notes { get; init; }

    public bool IsBoleta => DteTypes.IsBoleta(DteType);

    public static ChileanPrintout For(CompanyData data, Invoice invoice)
    {
        var track = invoice.EInvoice?.Chile;
        var choices = invoice.EInvoiceDetails?.Chile;
        var customer = data.GetCustomer(invoice.CustomerId);
        var type = track?.DteType ?? choices?.DteType ?? DteTypes.Factura;
        var exempt = DteTypes.IsExempt(type);
        var anonymous = DteTypes.IsBoleta(type) && string.IsNullOrWhiteSpace(customer?.TaxNumber);
        return Seller(data, new ChileanPrintout
        {
            DteType = type,
            Folio = track?.Folio ?? 0,
            IssueDate = invoice.IssueDate,
            DueDate = choices?.PaymentForm == 2 ? invoice.DueDate : null,
            PaymentForm = choices?.PaymentForm ?? 1,
            BuyerName = anonymous ? string.Empty : customer?.CompanyName ?? customer?.Name ?? string.Empty,
            BuyerRut = anonymous ? null : customer?.TaxNumber,
            BuyerGiro = customer?.EInvoicing?.ChileGiro,
            BuyerAddress = anonymous ? null : customer?.Address.Street,
            BuyerComuna = anonymous ? null : customer?.EInvoicing?.ChileComuna,
            BuyerCity = anonymous ? null : customer?.Address.City,
            Lines = invoice.LineItems.Select(l => new ChilePrintLine(l.Description, l.Quantity, l.Unit, l.UnitPrice, l.Subtotal)).ToList(),
            References = choices?.References.Select(r => new ChilePrintReference(ReferenceName(r.Type), r.Folio, r.Date, null)).ToList() ?? [],
            Neto = exempt ? 0 : invoice.Total - invoice.TaxAmount,
            Exento = exempt ? invoice.Total : 0,
            Iva = exempt ? 0 : invoice.TaxAmount,
            Total = invoice.Total,
            Timbre = track?.Timbre,
            Notes = string.IsNullOrWhiteSpace(invoice.Notes) ? null : invoice.Notes.Trim()
        });
    }

    /// <summary>A nota de crédito or débito, whose reference names the DTE it changes and what it does to it (CodRef).</summary>
    public static ChileanPrintout ForNote(CompanyData data, CorrectionNote note, Invoice original)
    {
        var track = note.EInvoice?.Chile;
        var customer = data.GetCustomer(note.CustomerId);
        var originalTrack = original.EInvoice?.Chile;
        var originalType = originalTrack?.DteType ?? original.EInvoiceDetails?.Chile?.DteType ?? DteTypes.Factura;
        var exempt = DteTypes.IsExempt(originalType);
        var code = ChileBuyerActions.ReferenceCodes.FirstOrDefault(c => c.Code == note.NoteReasonCode);
        return Seller(data, new ChileanPrintout
        {
            DteType = track?.DteType ?? (note.Kind == DocumentKind.DebitNote ? DteTypes.DebitNote : DteTypes.CreditNote),
            Folio = track?.Folio ?? 0,
            IssueDate = note.Date,
            BuyerName = customer?.CompanyName ?? customer?.Name ?? string.Empty,
            BuyerRut = customer?.TaxNumber,
            BuyerGiro = customer?.EInvoicing?.ChileGiro,
            BuyerAddress = customer?.Address.Street,
            BuyerComuna = customer?.EInvoicing?.ChileComuna,
            BuyerCity = customer?.Address.City,
            Lines = note.Lines.Select(l => new ChilePrintLine(l.Description, l.Quantity, null,
                l.Quantity == 0 ? l.Taxable : Math.Round(l.Taxable / l.Quantity, 0, MidpointRounding.AwayFromZero), l.Taxable)).ToList(),
            References =
            [
                new ChilePrintReference(DteTypes.Name(originalType), (originalTrack?.Folio ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    original.IssueDate, code == null ? note.ReasonText : $"{code.Name}. {note.ReasonText}".TrimEnd(' ', '.') + ".")
            ],
            Neto = exempt ? 0 : note.Taxable,
            Exento = exempt ? note.Taxable : 0,
            Iva = note.Tax,
            Total = note.Total,
            Timbre = track?.Timbre
        });
    }

    public static string ReferenceName(string type) => type switch
    {
        "801" => "Orden de compra",
        "802" => "Nota de pedido",
        "803" => "Contrato",
        "HES" => "Hoja de entrada de servicios",
        _ when int.TryParse(type, out var dte) => DteTypes.Name(dte),
        _ => type
    };

    private static ChileanPrintout Seller(CompanyData data, ChileanPrintout printout)
    {
        var company = data.Settings.Company;
        var chile = data.Settings.EInvoicing?.Chile;
        var street = string.Join(", ", new[] { company.Address, chile?.Comuna, company.City }.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()).Distinct());
        var contact = string.Join(" · ", new[] { company.Phone, company.Email }.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()));
        printout.SellerName = string.IsNullOrWhiteSpace(chile?.LegalName) ? company.Name : chile.LegalName;
        printout.SellerRut = ChileRut.Format(EInvoiceSettingsDraft.HomeRegistration(data)?.Number);
        printout.SellerGiro = chile?.Giro ?? string.Empty;
        printout.SellerLines = new[] { street, contact }.Where(l => l.Length > 0).ToList();
        printout.SiiUnit = chile?.SiiUnit ?? string.Empty;
        printout.ResolutionNumber = chile?.ResolutionNumber ?? 0;
        printout.ResolutionYear = chile?.ResolutionDate?.Year ?? 0;
        return printout;
    }
}
