using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using Says = ArgoBooks.Core.EInvoicing.Mexican.CfdiCancellationMessages;

namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>The parameters of Facturapi's cancel call (DELETE /invoices/{invoice_id}?motive=&amp;substitution=), which Argo keeps as the cancellation's file.</summary>
public sealed record CfdiCancellationRequest(string? InvoiceId, string Motive, string? Substitution)
{
    public byte[] ToJson()
    {
        var json = new JsonObject { ["invoice_id"] = InvoiceId, ["motive"] = Motive };
        if (Substitution != null)
            json["substitution"] = Substitution;
        return Encoding.UTF8.GetBytes(json.ToJsonString());
    }

    /// <summary>The request a cancellation's file holds, or null when the file isn't one.</summary>
    public static CfdiCancellationRequest? Read(byte[]? file)
    {
        if (file is not { Length: > 0 })
            return null;
        try
        {
            return JsonNode.Parse(file) is JsonObject json && FacturapiAnswer.Text(json["motive"]) is { Length: > 0 } motive
                ? new CfdiCancellationRequest(FacturapiAnswer.Text(json["invoice_id"]), motive, FacturapiAnswer.Text(json["substitution"]))
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The path and query of the cancel call.</summary>
    public string Path => "/invoices/" + Uri.EscapeDataString(InvoiceId ?? string.Empty) + "?motive=" + Uri.EscapeDataString(Motive)
                          + (Substitution == null ? string.Empty : "&substitution=" + Uri.EscapeDataString(Substitution));
}

/// <summary>Asking the SAT, through Facturapi, to cancel a stamped CFDI with a motive.</summary>
public static class CfdiCancellation
{
    /// <summary>Comprobante emitido con errores con relación: a corrected CFDI replaces this one, quoted as the substitution.</summary>
    public const string ReplacedMotive = "01";

    /// <summary>Comprobante emitido con errores sin relación, which a cancellation in full uses unless the owner picks another.</summary>
    public const string DefaultMotive = "02";

    /// <summary>Operación nominativa relacionada en una factura global, which only cancels a global invoice to the general public.</summary>
    public const string GlobalMotive = "04";

    /// <summary>The kind of receipt the SAT's acuse de cancelación is kept as.</summary>
    public const string AcuseKind = "Acuse";

    private const string FileSuffix = "-cancelacion.json";

    /// <summary>What stops a cancellation going out, such as payment complements still standing on the invoice, and what stops a CFDI relating to one the SAT can't relate it to.</summary>
    public static IReadOnlyList<EInvoiceProblem> Check(CompanyData data, EInvoiceDocument document)
    {
        var kind = MexicoDocuments.KindOf(data, document);
        if (kind == CfdiKind.Cancellation)
            return MexicoDocuments.NoteOf(data, document) is { } note && data.GetInvoice(note.InvoiceId) is { } invoice
                ? CheckCancellation(data, note, invoice)
                : [];

        var (relationship, related) = CfdiRelations.Related(data, document);
        if (relationship == null || related == null)
            return [];
        if (!IsStamped(related))
            return [Problem("ARGO-MX-RELATED-UUID", Says.NotStamped, Says.NotStampedStep)];
        // A replacement relates to a CFDI being cancelled or already cancelled by design; a credit or debit note can't.
        if (relationship == CfdiRelations.Replaces)
            return [];
        if (CancelledOn(related.EInvoice!) != null)
            return [Problem("ARGO-MX-CANCELLED", Says.AlreadyCancelled, Says.AlreadyCancelledStep)];
        return Cancellations(data, related, null).Any()
            ? [Problem("ARGO-MX-CANCELLING", Says.AlreadyCancelling, Says.AlreadyCancellingStep)]
            : [];
    }

    /// <summary>Writes the cancellation request the outbox sends for a corrective document that cancels the invoice.</summary>
    public static EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record)
    {
        var note = MexicoDocuments.NoteOf(data, document);
        var original = note == null ? null : data.GetInvoice(note.InvoiceId)?.EInvoice;
        var request = new CfdiCancellationRequest(original?.Ids.FacturapiId, MotiveOf(note), null);
        // The route reads this id as the request having reached Facturapi, and a cancellation sent again after a refusal hasn't yet.
        record.Ids.FacturapiId = null;
        return new EInvoiceFile { Content = request.ToJson(), FileName = document.Number + FileSuffix, Format = EInvoiceFormat.Cfdi40, MediaType = "application/json" };
    }

    /// <summary>The motive the note cancels with: 01 when a replacement fixes the details, otherwise the one the owner chose, 02 by default.</summary>
    public static string MotiveOf(CorrectionNote? note) =>
        note?.Correction == CorrectionKind.FixDetails ? ReplacedMotive
        : string.IsNullOrWhiteSpace(note?.SatMotive) ? DefaultMotive
        : note.SatMotive.Trim();

    /// <summary>The payments on the invoice whose payment complements stand, which the SAT won't let the invoice be cancelled under.</summary>
    public static IEnumerable<Payment> StandingComplements(CompanyData data, Invoice invoice) =>
        data.Payments.Where(p => p.InvoiceId == invoice.Id
                                 && p.EInvoice is { Status: EInvoiceStatus.WaitingToSend or EInvoiceStatus.Sending or EInvoiceStatus.Accepted
                                     or EInvoiceStatus.AcceptedNotDelivered } record
                                 && CancelledOn(record) == null);

    /// <summary>When the SAT cancelled the record's CFDI, for the invoice's own record or the request that cancelled it, or null while it stands.</summary>
    public static DateTime? CancelledOn(EInvoiceRecord record) =>
        record.Country == EInvoiceCountry.Mexico ? record.History.LastOrDefault(h => h.Text == FacturapiMessages.Cancelled)?.At : null;

    /// <summary>True for the record of a cancellation request rather than of a CFDI.</summary>
    public static bool IsRequest(EInvoiceRecord record) =>
        record.Country == EInvoiceCountry.Mexico && record.FileName?.EndsWith(FileSuffix, StringComparison.Ordinal) == true;

    /// <summary>True when Facturapi stamped the invoice, so the SAT knows it by its folio fiscal.</summary>
    public static bool IsStamped(Invoice invoice) =>
        invoice.EInvoice is { Status: EInvoiceStatus.Accepted or EInvoiceStatus.AcceptedNotDelivered, Ids: { Uuid.Length: > 0, FacturapiId.Length: > 0 } };

    private static List<EInvoiceProblem> CheckCancellation(CompanyData data, CorrectionNote note, Invoice invoice)
    {
        if (!IsStamped(invoice))
            return [Problem("ARGO-MX-UUID", Says.NotStamped, Says.NotStampedStep)];
        if (CancelledOn(invoice.EInvoice!) != null)
            return [Problem("ARGO-MX-CANCELLED", Says.AlreadyCancelled, Says.AlreadyCancelledStep)];

        var problems = new List<EInvoiceProblem>();
        if (Cancellations(data, invoice, note).Any())
            problems.Add(Problem("ARGO-MX-CANCELLING", Says.AlreadyCancelling, Says.AlreadyCancellingStep));

        var motive = MotiveOf(note);
        var motiveField = new EInvoiceFieldRef { Target = EInvoiceFieldTarget.Invoice, Name = nameof(CorrectionNote.SatMotive) };
        if (note.Correction != CorrectionKind.FixDetails)
        {
            if (motive == ReplacedMotive)
                problems.Add(Problem("ARGO-MX-MOTIVE-01", Says.MotiveOneOnlyForReplacing, Says.MotiveOneOnlyForReplacingStep, motiveField));
            else if (SatCatalogs.CancellationMotives.All(m => m.Code != motive))
                problems.Add(Problem("ARGO-MX-MOTIVE", Says.MotiveUnknown, Says.MotiveUnknownStep, motiveField));
            else if (motive == GlobalMotive && !ToGeneralPublic(data, invoice))
                problems.Add(Problem("ARGO-MX-MOTIVE-04", Says.MotiveFourOnlyForGlobal, Says.MotiveFourOnlyForGlobalStep, motiveField));
        }

        if (StandingComplements(data, invoice).Any())
            problems.Add(Problem("ARGO-MX-COMPLEMENTS", Says.ComplementsStanding, Says.ComplementsStandingStep));

        var company = SatCatalogs.IsCompanyRfc(EInvoiceSettingsDraft.HomeRegistration(data)?.Number);
        if (note.Date.Date > SatCatalogs.CancelBy(invoice.IssueDate, company))
            problems.Add(Problem("ARGO-MX-DEADLINE", Says.DeadlinePassed, Says.DeadlinePassedStep));
        return problems;
    }

    /// <summary>The other cancellations of the invoice that went out and that the SAT hasn't refused.</summary>
    private static IEnumerable<CorrectionNote> Cancellations(CompanyData data, Invoice invoice, CorrectionNote? leaveOut) =>
        CorrectionNotes.For(data, invoice.Id).Where(n => n != leaveOut && n.Id != leaveOut?.Id
                                                         && n.Status == CorrectionNoteStatus.Issued
                                                         && n.Correction is CorrectionKind.CancelInFull or CorrectionKind.FixDetails
                                                         && n.EInvoice is { Status: not (EInvoiceStatus.Rejected or EInvoiceStatus.RejectedByCustomer or EInvoiceStatus.NotNeeded) });

    // The SAT's guide to cancellation scenarios uses motive 04 only for a global invoice to the general public.
    private static bool ToGeneralPublic(CompanyData data, Invoice invoice) =>
        data.GetCustomer(invoice.CustomerId) is not { } customer || CustomerKind.IsConsumer(customer)
        || string.Equals(customer.TaxNumber?.Trim(), SatCatalogs.GeneralPublicRfc, StringComparison.OrdinalIgnoreCase);

    private static EInvoiceProblem Problem(string code, string meaning, string step, EInvoiceFieldRef? field = null) => new()
    {
        Source = EInvoiceProblemSource.Check, Code = code, Meaning = meaning, WhatToDo = [step], Field = field
    };
}
