using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Chilean;
using ArgoBooks.Core.EInvoicing.Peruvian;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Core.EInvoicing;

/// <summary>
/// The number a Peruvian or Chilean document takes: the next of its Nubefact series, or the next folio of its type's CAF.
/// A claimed number is kept on the document as a series number whose scope names the series (PE:F001) or the DTE type (CL:33).
/// </summary>
public static class PeruChileNumbers
{
    private const string PeruScope = "PE:";
    private const string ChileScope = "CL:";

    /// <summary>The number an invoice would take, or null outside Peru and Chile or when no series or folios are set up for it.</summary>
    public static string? ForInvoice(CompanyData data, Invoice? invoice, DateTime today) => EInvoiceCountries.Of(data) switch
    {
        EInvoiceCountry.Peru when PeruSettings(data) is { } settings
            && SeriesFor(settings, invoice?.EInvoiceDetails?.Peru?.Type ?? PeruDocumentType.Factura, null, invoice?.EInvoiceDetails?.Peru?.Serie) is { } series
            => PeruDocuments.Number(series.Serie, Free(data, series)),
        EInvoiceCountry.Chile when ChileSettings(data) is { } settings
            && ChileModule.NextCaf(settings, invoice?.EInvoiceDetails?.Chile?.DteType ?? DteTypes.Factura, today) is { } caf
            => DteTypes.Number(caf.Type, Math.Max(caf.NextFolio, caf.From)),
        _ => null
    };

    /// <summary>The number a credit or debit note on <paramref name="original"/> would take.</summary>
    public static string? ForNote(CompanyData data, Invoice original, CorrectionNote note, DateTime today)
    {
        var credit = note.Kind == DocumentKind.CreditNote;
        switch (EInvoiceCountries.Of(data))
        {
            case EInvoiceCountry.Peru when PeruSettings(data) is { } settings:
                var type = credit ? PeruDocumentType.CreditNote : PeruDocumentType.DebitNote;
                if (SeriesFor(settings, type, ModifiedType(original), null) is { } series)
                    return PeruDocuments.Number(series.Serie, series.Type == type ? Free(data, series) : 1);
                return null;
            case EInvoiceCountry.Chile when ChileSettings(data) is { } settings:
                var dte = credit ? DteTypes.CreditNote : DteTypes.DebitNote;
                return ChileModule.NextCaf(settings, dte, today) is { } caf ? DteTypes.Number(dte, Math.Max(caf.NextFolio, caf.From)) : null;
            default:
                return null;
        }
    }

    /// <summary>The comprobante a note modifies: a factura, or a boleta when the invoice went as one.</summary>
    public static PeruDocumentType ModifiedType(Invoice original) =>
        original.EInvoice?.Peru?.Type ?? original.EInvoiceDetails?.Peru?.Type ?? PeruDocumentType.Factura;

    /// <summary>The Peruvian comprobante type a document is issued as.</summary>
    public static PeruDocumentType PeruTypeOf(Invoice invoice, CorrectionNote? note) => note == null
        ? invoice.EInvoiceDetails?.Peru?.Type ?? PeruDocumentType.Factura
        : note.Kind == DocumentKind.CreditNote ? PeruDocumentType.CreditNote : PeruDocumentType.DebitNote;

    /// <summary>The Chilean DTE type a document is issued as.</summary>
    public static int ChileTypeOf(Invoice invoice, CorrectionNote? note) => note == null
        ? invoice.EInvoiceDetails?.Chile?.DteType ?? DteTypes.Factura
        : note.Kind == DocumentKind.CreditNote ? DteTypes.CreditNote : DteTypes.DebitNote;

    /// <summary>
    /// Takes the next number of the document's Nubefact series or the next folio of its CAF and moves the series or CAF on,
    /// or returns null when none is set up for it. A Peruvian debit note with no series of its own gets one beside its credit notes' series.
    /// </summary>
    public static ClaimedNumber? Claim(CompanyData data, EInvoiceCountry country, Invoice invoice, CorrectionNote? note, DateTime today)
    {
        var kind = note?.Kind ?? DocumentKind.Invoice;
        var date = note?.Date ?? invoice.IssueDate;
        if (country == EInvoiceCountry.Peru && PeruSettings(data) is { } peru)
        {
            var type = PeruTypeOf(invoice, note);
            var modifies = note != null ? ModifiedType(invoice) : (PeruDocumentType?)null;
            if (SeriesFor(peru, type, modifies, note == null ? invoice.EInvoiceDetails?.Peru?.Serie : null) is not { } series)
                return null;
            if (series.Type != type)
            {
                series = new PeruSeries { Type = type, Modifies = modifies, Serie = series.Serie, NextNumber = 1 };
                peru.Series.Add(series);
            }
            var numero = Free(data, series);
            series.NextNumber = numero + 1;
            return new ClaimedNumber(PeruDocuments.Number(series.Serie, numero),
                new SeriesNumber { Kind = kind, Year = date.Year, Number = numero, Scope = PeruScope + PeruCode(series) });
        }

        if (country == EInvoiceCountry.Chile && ChileSettings(data) is { } chile)
        {
            var type = ChileTypeOf(invoice, note);
            if (ChileModule.NextCaf(chile, type, today) is not { } caf)
                return null;
            var folio = Math.Max(caf.NextFolio, caf.From);
            caf.NextFolio = folio + 1;
            return new ClaimedNumber(DteTypes.Number(type, folio),
                new SeriesNumber { Kind = kind, Year = date.Year, Number = folio, Scope = ChileScope + type.ToString(CultureInfo.InvariantCulture) });
        }
        return null;
    }

    /// <summary>
    /// Gives back a number no document went out with, when its series or CAF gave nothing after it, and returns true;
    /// returns false for a number that isn't a Peruvian or Chilean one.
    /// </summary>
    public static bool Release(CompanyData data, SeriesNumber number)
    {
        if (number.Scope is not { } scope)
            return false;
        if (scope.StartsWith(PeruScope, StringComparison.Ordinal))
        {
            var series = PeruSettings(data)?.Series.FirstOrDefault(s => PeruCode(s) == scope[PeruScope.Length..]);
            if (series != null && series.NextNumber == number.Number + 1)
                series.NextNumber = number.Number;
            return true;
        }
        if (scope.StartsWith(ChileScope, StringComparison.Ordinal))
        {
            if (int.TryParse(scope[ChileScope.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var type)
                && ChileSettings(data)?.Cafs.FirstOrDefault(c => c.Type == type && c.From <= number.Number && number.Number <= c.To) is { } caf
                && caf.NextFolio == number.Number + 1)
                caf.NextFolio = number.Number;
            return true;
        }
        return false;
    }

    /// <summary>
    /// Whether an invoice sent again takes a new number: SUNAT keeps a comprobante it rejected, so Nubefact refuses its number
    /// a second time, while a comprobante Argo's own checks stopped, or Nubefact refused before SUNAT saw it, keeps its number.
    /// </summary>
    public static bool TakesNewNumber(EInvoiceRecord? rejected) =>
        rejected is { Status: EInvoiceStatus.Rejected, Country: EInvoiceCountry.Peru, Peru.Answer: PeruSunatAnswer.Rejected };

    /// <summary>The series a Peruvian document goes in: the one chosen if it fits, else the first of its type, and for a debit note with no series of its own, its credit notes' series.</summary>
    public static PeruSeries? SeriesFor(PeruEInvoiceSettings settings, PeruDocumentType type, PeruDocumentType? modifies, string? serie)
    {
        bool Fits(PeruSeries s, PeruDocumentType t) => s.Type == t && (modifies == null || (s.Modifies ?? PeruDocumentType.Factura) == modifies);
        var own = settings.Series.Where(s => Fits(s, type) && s.Serie.Length > 0).ToList();
        if (own.Count > 0)
            return own.FirstOrDefault(s => s.Serie == serie) ?? own[0];
        return type == PeruDocumentType.DebitNote
            ? settings.Series.FirstOrDefault(s => Fits(s, PeruDocumentType.CreditNote) && s.Serie.Length > 0)
            : null;
    }

    // The series' own next number, past any number a document already carries, so a next number typed too low never repeats one.
    private static int Free(CompanyData data, PeruSeries series)
    {
        var numero = Math.Max(series.NextNumber, 1);
        var taken = Taken(data);
        while (taken.Contains(PeruDocuments.Number(series.Serie, numero)))
            numero++;
        return numero;
    }

    private static HashSet<string> Taken(CompanyData data) =>
        [.. data.Invoices.Where(i => i.EInvoice != null).Select(i => i.InvoiceNumber).Concat((data.CorrectionNotes ?? []).Where(n => n.EInvoice != null).Select(n => n.Number))];

    private static string PeruCode(PeruSeries series) => $"{(int)series.Type}:{series.Serie}";

    private static PeruEInvoiceSettings? PeruSettings(CompanyData data) => data.Settings.EInvoicing?.Peru;

    private static ChileEInvoiceSettings? ChileSettings(CompanyData data) => data.Settings.EInvoicing?.Chile;
}
