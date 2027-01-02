using System.Text.Json;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.EInvoicing.Peruvian;

/// <summary>One line of a printed comprobante: the value before IGV, the price with it, and the line's value before IGV.</summary>
public sealed record PeruPrintLine(decimal Quantity, string Unit, string Description, decimal UnitValue, decimal UnitPrice, decimal Value)
{
    public decimal Amount => Math.Round(Quantity * UnitPrice, 2, MidpointRounding.AwayFromZero);
}

public sealed record PeruPrintInstalment(int Number, DateTime DueDate, decimal Amount);

/// <summary>Everything the representación impresa of a comprobante shows, read from the invoice or note and Nubefact's answer.</summary>
public sealed class PeruvianPrintout
{
    public PeruDocumentType Type { get; init; }
    public string Number { get; init; } = string.Empty;
    public DateTime IssuedAt { get; init; }
    public DateTime? DueDate { get; init; }
    public string Currency { get; init; } = "PEN";

    public string TradeName { get; private set; } = string.Empty;
    public string LegalName { get; private set; } = string.Empty;
    public string Ruc { get; private set; } = string.Empty;
    public List<string> SellerLines { get; private set; } = [];

    public string BuyerName { get; init; } = string.Empty;
    public string BuyerIdType { get; init; } = PeruDocuments.NoDocument;
    public string? BuyerId { get; init; }
    public string? BuyerAddress { get; init; }

    public List<PeruPrintLine> Lines { get; init; } = [];
    public decimal Gravada { get; init; }
    public decimal Exonerada { get; init; }
    public decimal Inafecta { get; init; }
    public decimal Igv { get; init; }
    public decimal IgvRate { get; init; }
    public decimal Total { get; init; }

    public bool OnCredit { get; init; }
    public List<PeruPrintInstalment> Instalments { get; init; } = [];
    public string? PaidWith { get; init; }
    public string? TableNote { get; init; }
    public string? Notes { get; init; }

    public PeruDocumentType? ModifiesType { get; init; }
    public string? ModifiesNumber { get; init; }
    public DateTime? ModifiesDate { get; init; }
    public string? ReasonCode { get; init; }
    public string? ReasonName { get; init; }
    public string? ReasonText { get; init; }

    public string? QrText { get; init; }
    public string? Hash { get; init; }
    public string? Link { get; init; }

    public bool IsNote => Type is PeruDocumentType.CreditNote or PeruDocumentType.DebitNote;

    /// <summary>The printout of an invoice Nubefact has answered for.</summary>
    public static PeruvianPrintout For(CompanyData data, Invoice invoice)
    {
        var track = invoice.EInvoice?.Peru;
        var choices = invoice.EInvoiceDetails?.Peru;
        var customer = data.GetCustomer(invoice.CustomerId);
        var rate = Rate(invoice.TaxParts.Select(p => p.Percent), invoice.TaxRate);
        var lines = invoice.LineItems.Select(l => Line(l.Quantity, l.UnitCode, l.Description, l.UnitPrice, invoice.PricesIncludeTax, rate)).ToList();
        var total = invoice.Total;
        var type = track?.Type ?? choices?.Type ?? PeruDocumentType.Factura;
        var sent = Split(invoice.EInvoice?.File)
                   ?? Split(NubefactPayload.For(data, EInvoiceIssuer.DocumentFor(data, EInvoiceCountry.Peru, invoice, null), track));
        var anonymous = type == PeruDocumentType.Boleta && string.IsNullOrWhiteSpace(customer?.TaxNumber);
        return Seller(data, new PeruvianPrintout
        {
            Type = type,
            Number = track?.Number ?? invoice.InvoiceNumber,
            IssuedAt = IssuedOn(invoice.IssueDate, invoice.EInvoice),
            DueDate = choices?.OnCredit == true ? invoice.DueDate : null,
            Currency = string.IsNullOrWhiteSpace(invoice.OriginalCurrency) ? "PEN" : invoice.OriginalCurrency,
            BuyerName = anonymous ? "CLIENTES VARIOS" : customer?.CompanyName ?? customer?.Name ?? string.Empty,
            BuyerIdType = anonymous ? PeruDocuments.NoDocument : customer?.EInvoicing?.PeruIdentityType ?? PeruDocuments.Ruc,
            BuyerId = anonymous ? null : customer?.TaxNumber,
            BuyerAddress = anonymous ? null : Address(customer?.Address),
            Lines = lines,
            Gravada = sent?.Gravada ?? total - invoice.TaxAmount,
            Exonerada = sent?.Exonerada ?? 0,
            Inafecta = sent?.Inafecta ?? 0,
            Igv = invoice.TaxAmount,
            IgvRate = rate,
            Total = total,
            OnCredit = choices?.OnCredit == true,
            Instalments = choices?.Instalments.Select((c, i) => new PeruPrintInstalment(i + 1, c.DueDate, c.Amount)).ToList() ?? [],
            PaidWith = choices?.PaidWith,
            TableNote = choices?.TableNote,
            Notes = string.IsNullOrWhiteSpace(invoice.Notes) ? null : invoice.Notes.Trim(),
            QrText = track?.QrText,
            Hash = track?.Hash,
            Link = track?.Link
        });
    }

    /// <summary>The printout of a nota de crédito or débito, which names the comprobante it modifies and SUNAT's reason code.</summary>
    public static PeruvianPrintout ForNote(CompanyData data, CorrectionNote note, Invoice original)
    {
        var track = note.EInvoice?.Peru;
        var customer = data.GetCustomer(note.CustomerId);
        var rate = Rate(note.TaxParts.Select(p => p.Percent), original.TaxRate);
        var originalType = original.EInvoice?.Peru?.Type ?? original.EInvoiceDetails?.Peru?.Type ?? PeruDocumentType.Factura;
        var type = track?.Type ?? (note.Kind == DocumentKind.DebitNote ? PeruDocumentType.DebitNote : PeruDocumentType.CreditNote);
        var reasons = type == PeruDocumentType.DebitNote ? PeruDocuments.DebitReasons : PeruDocuments.CreditReasons;
        var reason = reasons.FirstOrDefault(r => r.SunatCode == note.NoteReasonCode);
        var sent = Split(note.EInvoice?.File);
        var lines = note.Lines.Select(l =>
        {
            var value = Math.Round(l.Taxable, 2, MidpointRounding.AwayFromZero);
            var unitValue = l.Quantity == 0 ? value : Math.Round(value / l.Quantity, 2, MidpointRounding.AwayFromZero);
            return new PeruPrintLine(l.Quantity, "NIU", l.Description, unitValue, Math.Round(unitValue * (1 + rate / 100m), 2, MidpointRounding.AwayFromZero), value);
        }).ToList();
        return Seller(data, new PeruvianPrintout
        {
            Type = type,
            Number = track?.Number ?? note.Number,
            IssuedAt = IssuedOn(note.Date, note.EInvoice),
            Currency = string.IsNullOrWhiteSpace(original.OriginalCurrency) ? "PEN" : original.OriginalCurrency,
            BuyerName = customer?.CompanyName ?? customer?.Name ?? string.Empty,
            BuyerIdType = customer?.EInvoicing?.PeruIdentityType ?? PeruDocuments.Ruc,
            BuyerId = customer?.TaxNumber,
            BuyerAddress = Address(customer?.Address),
            Lines = lines,
            Gravada = sent?.Gravada ?? note.Taxable,
            Exonerada = sent?.Exonerada ?? 0,
            Inafecta = sent?.Inafecta ?? 0,
            Igv = note.Tax,
            IgvRate = rate,
            Total = note.Total,
            ModifiesType = originalType,
            ModifiesNumber = original.EInvoice?.Peru?.Number ?? original.InvoiceNumber,
            ModifiesDate = original.IssueDate,
            ReasonCode = reason?.SunatCode ?? note.NoteReasonCode,
            ReasonName = reason?.Name,
            ReasonText = note.ReasonText,
            QrText = track?.QrText,
            Hash = track?.Hash,
            Link = track?.Link
        });
    }

    private sealed record Operations(decimal Gravada, decimal Exonerada, decimal Inafecta);

    private static Operations? Split(byte[]? file)
    {
        if (file == null)
            return null;
        try
        {
            return Split(JsonNode.Parse(file));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // The gravada, exonerada and inafecta amounts are the ones sent to Nubefact, which split them line by line.
    private static Operations? Split(JsonNode? json)
    {
        if (json is not JsonObject body || body["total_gravada"] == null)
            return null;
        decimal Of(string name) => body[name]?.GetValueKind() == JsonValueKind.Number
            && decimal.TryParse(body[name]!.ToJsonString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number) ? number : 0m;
        return new Operations(Of("total_gravada"), Of("total_exonerada"), Of("total_inafecta"));
    }

    // The fecha de emisión is the document's own date, the one sent to SUNAT, shown with the local time it went out.
    private static DateTime IssuedOn(DateTime date, EInvoiceRecord? record) =>
        date.Date + (record?.IssuedAt is { } at ? DateTime.SpecifyKind(at, DateTimeKind.Utc).ToLocalTime().TimeOfDay : TimeSpan.Zero);

    private static PeruvianPrintout Seller(CompanyData data, PeruvianPrintout printout)
    {
        var company = data.Settings.Company;
        var settings = data.Settings.EInvoicing?.Peru;
        var street = string.Join(", ", new[] { company.Address, company.City, company.ProvinceState }.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()));
        var contact = string.Join(" · ", new[] { company.Phone, company.Email }.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()));
        printout.TradeName = company.Name;
        printout.LegalName = string.IsNullOrWhiteSpace(settings?.LegalName) ? company.Name : settings.LegalName;
        printout.Ruc = EInvoiceSettingsDraft.HomeRegistration(data)?.Number ?? string.Empty;
        printout.SellerLines = new[] { street, contact }.Where(l => l.Length > 0).ToList();
        return printout;
    }

    // IGV and the municipal tax IPM print together as the one IGV rate, such as 18% or the restaurants' 15%.
    private static decimal Rate(IEnumerable<decimal> parts, decimal fallback)
    {
        var sum = parts.Sum();
        return sum > 0 ? sum : fallback * (fallback < 1 ? 100 : 1);
    }

    private static PeruPrintLine Line(decimal quantity, string? unitCode, string description, decimal unitPrice, bool gross, decimal rate)
    {
        var factor = 1 + rate / 100m;
        var withIgv = gross ? unitPrice : Math.Round(unitPrice * factor, 2, MidpointRounding.AwayFromZero);
        var withoutIgv = gross ? Math.Round(unitPrice / factor, 2, MidpointRounding.AwayFromZero) : unitPrice;
        var value = gross
            ? Math.Round(quantity * unitPrice / factor, 2, MidpointRounding.AwayFromZero)
            : Math.Round(quantity * unitPrice, 2, MidpointRounding.AwayFromZero);
        return new PeruPrintLine(quantity, unitCode == "E48" ? "ZZ" : "NIU", description, withoutIgv, withIgv, value);
    }

    private static string? Address(Models.Common.Address? address)
    {
        if (address == null)
            return null;
        var text = string.Join(", ", new[] { address.Street, address.City, address.State }.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()));
        return text.Length == 0 ? null : text;
    }
}
