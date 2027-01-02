using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Spain;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.EInvoicing.Spanish;

/// <summary>What sending a corrected record did: the problems that stopped it, or the step that takes it back while it hasn't gone.</summary>
public sealed record VerifactuCorrection(IReadOnlyList<EInvoiceProblem> Problems, Action? Undo);

/// <summary>The two records the owner makes by hand: a corrected record (subsanación) and a cancellation (anulación).</summary>
public static class VerifactuActions
{
    /// <summary>
    /// Makes a new record for a document from its current details, as the AEAT asks after it accepted a record with errors or refused one,
    /// and queues it. The earlier record stays on the chain unchanged.
    /// </summary>
    public static VerifactuCorrection SendCorrected(CompanyData data, Invoice invoice, CorrectionNote? note, DateTime now)
    {
        var record = note != null ? note.EInvoice : invoice.EInvoice;
        if (record is not { Country: EInvoiceCountry.Spain, Format: EInvoiceFormat.Verifactu } || invoice.Spain?.Cancellation != null)
            return new VerifactuCorrection([], null);

        var document = EInvoiceIssuer.DocumentFor(data, EInvoiceCountry.Spain, invoice, note);
        var problems = new SpainModule().Check(data, document);
        if (problems.Count > 0)
            return new VerifactuCorrection(problems, null);

        var earlier = VerifactuChain.Find(data, record.Ids.Huella);
        var held = earlier != null && SpainModule.IsHeld(data, earlier);
        var link = SpainModule.MakeAlta(data, document, subsanacion: true, rechazoPrevio: held ? null : "X");
        link.DocumentKind = note != null ? EInvoiceDocumentKind.CorrectionNote : EInvoiceDocumentKind.Invoice;
        link.DocumentId = note?.Id ?? invoice.Id;

        var before = Snapshot.Of(data, record, link.DocumentKind, link.DocumentId);
        VerifactuChain.Append(data, link);
        SpainModule.Stamp(record, link);
        var file = SpainModule.File(link);
        record.File = file.Content;
        record.FileName = file.FileName;
        record.FileCount++;
        record.Status = EInvoiceStatus.WaitingToSend;
        record.Problems = [];
        record.DecidedAt = null;
        record.Log(now, CorrectedWaiting, EInvoiceHistoryState.Waiting);
        EInvoiceIssuer.Queue(data, link.DocumentKind, link.DocumentId, record, now);

        return new VerifactuCorrection([], () =>
        {
            if (VerifactuChain.TakeBack(data, link))
                before.Restore(data, record);
        });
    }

    /// <summary>
    /// Makes the cancellation record for an invoice that should never have existed and queues it after the invoice's own record.
    /// Returns what takes it back while the AEAT hasn't seen it.
    /// </summary>
    public static Action Cancel(CompanyData data, Invoice invoice, DateTime now)
    {
        if (invoice.EInvoice is not { Country: EInvoiceCountry.Spain, Format: EInvoiceFormat.Verifactu } record || invoice.Spain?.Cancellation != null)
            return () => { };

        var alta = VerifactuChain.Find(data, record.Ids.Huella);
        var held = alta != null && SpainModule.IsHeld(data, alta);
        // An invoice record still waiting goes first in the same batch, so the AEAT holds it by the time the cancellation arrives.
        var nothingThere = !held && alta is not { Status: VerifactuLinkStatus.Waiting };
        var lastCancellation = VerifactuChain.Links(data).LastOrDefault(l => l.Kind == VerifactuLinkKind.Anulacion && l.Number == invoice.InvoiceNumber);
        var link = SpainModule.MakeAnulacion(data, invoice.InvoiceNumber, invoice.IssueDate, nothingThere,
            !nothingThere && lastCancellation is { Status: VerifactuLinkStatus.Rejected } ? "S" : null);
        link.DocumentKind = EInvoiceDocumentKind.Invoice;
        link.DocumentId = invoice.Id;
        VerifactuChain.Append(data, link);

        var cancellation = new EInvoiceRecord
        {
            Country = EInvoiceCountry.Spain, Format = EInvoiceFormat.Verifactu, Route = record.Route, Environment = record.Environment,
            Status = EInvoiceStatus.WaitingToSend, IssuedAt = now, FileCount = 1
        };
        SpainModule.Stamp(cancellation, link);
        var file = SpainModule.File(link);
        cancellation.File = file.Content;
        cancellation.FileName = file.FileName;
        cancellation.Log(now, CancellationWaiting, EInvoiceHistoryState.Waiting);

        var spainBefore = invoice.Spain;
        invoice.Spain = (spainBefore ?? new InvoiceSpain()) with { Cancellation = cancellation };
        var item = new EInvoiceOutboxItem
        {
            DocumentKind = EInvoiceDocumentKind.Invoice, DocumentId = invoice.Id, Country = EInvoiceCountry.Spain,
            Action = EInvoiceOutboxAction.FollowUp, FollowUp = VerifactuRoute.CancellationFollowUp, CreatedAt = now, NextAttemptAt = now
        };
        (data.EInvoiceOutbox ??= []).Add(item);

        return () =>
        {
            if (!VerifactuChain.TakeBack(data, link))
                return;
            invoice.Spain = spainBefore;
            data.EInvoiceOutbox?.Remove(item);
        };
    }

    private sealed record Snapshot(EInvoiceDocumentKind Kind, string Id, EInvoiceStatus Status, string IdsJson, byte[]? File, string? FileName,
        int FileCount, List<EInvoiceProblem> Problems, DateTime? DecidedAt, int HistoryCount, List<EInvoiceOutboxItem> Outbox)
    {
        public static Snapshot Of(CompanyData data, EInvoiceRecord record, EInvoiceDocumentKind kind, string id) => new(
            kind, id, record.Status, JsonSerializer.Serialize(record.Ids), record.File, record.FileName, record.FileCount, [.. record.Problems],
            record.DecidedAt, record.History.Count, data.EInvoiceOutbox?.Where(i => i.DocumentKind == kind && i.DocumentId == id).ToList() ?? []);

        public void Restore(CompanyData data, EInvoiceRecord record)
        {
            record.Status = Status;
            record.Ids = JsonSerializer.Deserialize<EInvoiceIdentifiers>(IdsJson) ?? new EInvoiceIdentifiers();
            record.File = File;
            record.FileName = FileName;
            record.FileCount = FileCount;
            record.Problems = Problems;
            record.DecidedAt = DecidedAt;
            if (record.History.Count > HistoryCount)
                record.History.RemoveRange(HistoryCount, record.History.Count - HistoryCount);
            var outbox = data.EInvoiceOutbox ??= [];
            outbox.RemoveAll(i => i.DocumentKind == Kind && i.DocumentId == Id);
            outbox.AddRange(Outbox);
        }
    }

    // The texts are constants because the windows translate them when they show them, and the translation tool reads constants.
    public const string CorrectedWaiting = "Corrected record (subsanación) waiting to go to the AEAT";
    public const string CancellationWaiting = "Cancellation record waiting to go to the AEAT";
}
