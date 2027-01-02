using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Chilean;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Peruvian;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Core.EInvoicing.Issuing;

/// <summary>Numbering for Peru and Chile, which take each document's number from the business's own Nubefact series or CAF folios.</summary>
public static partial class EInvoiceIssuer
{
    public const string NoPeruSeriesMeaning = "There is no Nubefact series for this type of comprobante.";
    public const string NoPeruSeriesStep = "In Settings, E-invoicing, type the series you added in Nubefact under Locales y series for this type.";
    public const string NoChileFoliosMeaning = "There are no folios left for this type of document.";
    public const string NoChileFoliosStep = "Request folios on sii.cl under Timbraje electrónico and load the CAF file in Settings, E-invoicing, Folios.";
    public const string SentAgainUnder = "Sent again as {1}, the next number of its series, since SUNAT keeps the rejected {0}";

    private static ClaimedNumber? ClaimNumber(CompanyData data, EInvoiceCountry country, Invoice invoice, CorrectionNote? note)
    {
        if (country is EInvoiceCountry.Peru or EInvoiceCountry.Chile)
            return PeruChileNumbers.Claim(data, country, invoice, note, Today());
        var numbering = new DocumentNumbering(data, country);
        return note == null
            ? numbering.Claim(DocumentKind.Invoice, invoice.IssueDate, place: PlaceOf(invoice))
            : numbering.Claim(note.Kind, note.Date, place: PlaceOf(invoice));
    }

    private static EInvoiceProblem[] NoNumber(EInvoiceCountry country) =>
    [
        country == EInvoiceCountry.Chile
            ? new EInvoiceProblem
            {
                Source = EInvoiceProblemSource.Check, Code = "ARGO-CL-CAF", Meaning = NoChileFoliosMeaning, WhatToDo = [NoChileFoliosStep],
                Field = new EInvoiceFieldRef { Target = EInvoiceFieldTarget.Settings, Name = "Cafs" }
            }
            : new EInvoiceProblem
            {
                Source = EInvoiceProblemSource.Check, Code = "ARGO-PE-NO-SERIES", Meaning = NoPeruSeriesMeaning, WhatToDo = [NoPeruSeriesStep],
                Field = new EInvoiceFieldRef { Target = EInvoiceFieldTarget.Settings, Name = "Series" }
            }
    ];

    /// <summary>Puts the series and number, or the DTE type and folio, on a Peruvian or Chilean record before its file is written.</summary>
    private static void TrackOwnNumber(EInvoiceIssue issue, EInvoiceRecord record, EInvoiceRecord? rejected, DateTime now)
    {
        var number = issue.Note?.Number ?? issue.Invoice.InvoiceNumber;
        var series = issue.Note?.Series ?? issue.Invoice.Series;
        if (issue.Country == EInvoiceCountry.Peru && series is { Scope: { } scope } && scope.StartsWith("PE:", StringComparison.Ordinal))
        {
            var dash = number.LastIndexOf('-');
            record.Peru = new PeruTrack
            {
                Type = PeruChileNumbers.PeruTypeOf(issue.Invoice, issue.Note),
                Serie = dash > 0 ? number[..dash] : number,
                Numero = series.Number,
                InDailySummary = issue.Note == null
                    ? PeruChileNumbers.PeruTypeOf(issue.Invoice, null) == PeruDocumentType.Boleta
                    : PeruChileNumbers.ModifiedType(issue.Invoice) == PeruDocumentType.Boleta
            };
            if (rejected?.Peru is { } before && before.Number != record.Peru.Number)
                record.Log(now, SentAgainUnder, [before.Number, record.Peru.Number]);
        }
        else if (issue.Country == EInvoiceCountry.Chile && series is { Scope: { } chileScope } && chileScope.StartsWith("CL:", StringComparison.Ordinal))
        {
            record.Chile = new ChileTrack { DteType = PeruChileNumbers.ChileTypeOf(issue.Invoice, issue.Note), Folio = series.Number };
        }
    }

    // A factura and its notes reach SUNAT by the end of the third day after their issue date, a boleta and its notes in the daily summary by the end of the seventh.
    internal static DateTime? OwnDeadline(EInvoiceRecord record, DateTime issuedOn) => record.Peru is { } track
        ? PeruDeadlines.SendBy(track.Type, issuedOn, track.InDailySummary).AddDays(1).AddTicks(-1)
        : null;

    /// <summary>Whether Nubefact or the SII already holds a document, so its number is used even though the answer isn't in yet.</summary>
    internal static bool HoldsNumber(EInvoiceRecord record) =>
        record.Peru is { Hash: not null } or { Answer: not PeruSunatAnswer.None } || record.Chile is { TrackId: not null };

    private static DateTime Today() => TimeZoneInfo.ConvertTime(Clock.GetUtcNow(), TimeZoneInfo.Local).Date;
}
