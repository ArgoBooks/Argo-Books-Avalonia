using System.Net;
using System.Text.Json.Nodes;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Utilities;
using Says = ArgoBooks.Core.EInvoicing.Mexican.CfdiCancellationMessages;

namespace ArgoBooks.Core.EInvoicing.Mexican;

public sealed partial class FacturapiRoute
{
    // The customer has three business days to answer in the SAT's portal, so checking hourly is soon enough.
    private static readonly TimeSpan CancellationAnswerEvery = TimeSpan.FromHours(1);
    private static readonly TimeSpan CancellationVerifyingEvery = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ReplacementOnItsWayEvery = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan ReplacementDraftEvery = TimeSpan.FromMinutes(15);

    private async Task<EInvoiceRouteResult> SendCancellationAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        if (CancellationOf(submission) is not { } target)
            return CancellationResults.Rejected(CancellationResults.Problem(EInvoiceProblemSource.Check, "ARGO-MX-UUID", null, Says.NotStamped, Says.NotStampedStep));
        if (CancellationKeyWait(target.Original) is { } waiting)
            return waiting;
        if (record.Ids.FacturapiId != null)
            return await CancellationStatusAsync(target, record, cancellationToken);

        var request = (CfdiCancellationRequest.Read(record.File) ?? new CfdiCancellationRequest(null, CfdiCancellation.MotiveOf(target.Note), null))
            with { InvoiceId = target.Original.Ids.FacturapiId };
        if (request.Motive == CfdiCancellation.ReplacedMotive)
        {
            if (context.Company.GetInvoice(target.Note.ReplacementInvoiceId ?? string.Empty) is not { } replacement)
                return CancellationResults.Rejected(CancellationResults.Problem(EInvoiceProblemSource.Check, "ARGO-MX-REPLACEMENT", null, Says.ReplacementGone, Says.ReplacementGoneStep));
            if (!CfdiCancellation.IsStamped(replacement))
            {
                var onItsWay = replacement.EInvoice is { Status: EInvoiceStatus.WaitingToSend or EInvoiceStatus.Sending };
                return new EInvoiceRouteResult
                {
                    Status = EInvoiceStatus.Sending, HistoryText = Says.WaitingForReplacement,
                    CheckAgainAfter = onItsWay ? ReplacementOnItsWayEvery : ReplacementDraftEvery
                };
            }
            request = request with { Substitution = replacement.EInvoice!.Ids.Uuid };
            record.File = request.ToJson();
        }

        var client = new FacturapiClient(context.Http, Key!);
        FacturapiAnswer answer;
        try
        {
            answer = await client.DeleteAsync(request.Path, cancellationToken);
        }
        catch (FacturapiUnreachableException ex)
        {
            return CancellationResults.Retry(ex.Message);
        }

        if (answer.Ok && answer.Json is JsonObject invoice)
        {
            CancellationSent(target, record, request);
            return await CancellationOutcomeAsync(client, target, record, invoice, cancellationToken);
        }
        if (CancellationPassing(answer) is { } passing)
            return passing;
        // A conflict means a cancellation is already under way or done, such as one whose answer was lost on the way back.
        if (answer.Status == HttpStatusCode.Conflict || answer.Code == "invoice_cancellation_in_progress")
        {
            CancellationSent(target, record, request);
            return await CancellationStatusAsync(target, record, cancellationToken);
        }
        return CancellationResults.Rejected(CancellationRefusal(answer));
    }

    private async Task<EInvoiceRouteResult> PollCancellationAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        if (submission.Record.Ids.FacturapiId == null)
            return await SendCancellationAsync(submission, cancellationToken);
        if (CancellationOf(submission) is not { } target)
            return CancellationResults.Rejected(CancellationResults.Problem(EInvoiceProblemSource.Check, "ARGO-MX-UUID", null, Says.NotStamped, Says.NotStampedStep));
        return CancellationKeyWait(target.Original) ?? await CancellationStatusAsync(target, submission.Record, cancellationToken);
    }

    private CancellationTarget? CancellationOf(EInvoiceSubmission submission) =>
        CorrectionNotes.All(context.Company).FirstOrDefault(n => n.Id == submission.DocumentId) is { } note
        && context.Company.GetInvoice(note.InvoiceId) is { EInvoice: { Ids.FacturapiId.Length: > 0 } original } invoice
            ? new CancellationTarget(note, invoice, original)
            : null;

    private EInvoiceRouteResult? CancellationKeyWait(EInvoiceRecord original)
    {
        if (Key is not { } key)
            return CancellationResults.Wait(Says.WaitingForKey, "No Facturapi key.");
        if (FacturapiClient.IsUserKey(key))
            return CancellationResults.Wait(FacturapiMessages.KeyRefused, "The Facturapi user key can't cancel CFDIs.");
        return FacturapiClient.IsTestKey(key) != (original.Environment == EInvoiceEnvironment.Test)
            ? CancellationResults.Wait(Says.KeyDoesNotMatch, "The Facturapi key is for another mode than the invoice was stamped in.")
            : null;
    }

    private async Task<EInvoiceRouteResult> CancellationStatusAsync(CancellationTarget target, EInvoiceRecord record, CancellationToken cancellationToken)
    {
        var client = new FacturapiClient(context.Http, Key!);
        FacturapiAnswer answer;
        try
        {
            answer = await client.GetAsync("/invoices/" + Uri.EscapeDataString(record.Ids.FacturapiId!), cancellationToken);
        }
        catch (FacturapiUnreachableException ex)
        {
            return CancellationResults.Retry(ex.Message);
        }

        if (answer.Ok && answer.Json is JsonObject invoice)
            return await CancellationOutcomeAsync(client, target, record, invoice, cancellationToken);
        if (CancellationPassing(answer) is { } passing)
            return passing;
        return answer.Status == HttpStatusCode.NotFound
            ? CancellationResults.Rejected(CancellationRefusal(answer))
            : CancellationResults.Retry($"Facturapi answered {(int)answer.Status} for invoice {record.Ids.FacturapiId}.");
    }

    // Facturapi's invoice says where the request stands: canceled once the SAT took it, else its cancellation_status.
    private async Task<EInvoiceRouteResult> CancellationOutcomeAsync(FacturapiClient client, CancellationTarget target, EInvoiceRecord record, JsonObject invoice,
        CancellationToken cancellationToken)
    {
        var status = FacturapiAnswer.Text(invoice["status"]);
        var state = FacturapiAnswer.Text(invoice["cancellation_status"]) ?? FacturapiAnswer.Text(invoice["cancellation"]?["status"]);
        if (status == "canceled" || state == "accepted")
        {
            var (acuse, unreachable) = await CancellationAcuseAsync(client, record.Ids.FacturapiId!, target.Note.Number, cancellationToken);
            if (unreachable != null)
                return CancellationResults.Retry(unreachable);
            target.Original.Log(Now, FacturapiMessages.Cancelled);
            if (acuse != null)
                target.Original.Receipts.Add(CopyOfAcuse(acuse));
            return new EInvoiceRouteResult { Status = EInvoiceStatus.Accepted, HistoryText = FacturapiMessages.Cancelled, Receipts = acuse == null ? [] : [acuse] };
        }

        switch (state)
        {
            case "pending":
                return new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, HistoryText = FacturapiMessages.WaitingForAcceptance, CheckAgainAfter = CancellationAnswerEvery };
            case "rejected":
                target.Original.Log(Now, Says.RefusedByCustomer, EInvoiceHistoryState.Failed);
                return CancellationResults.Rejected(CancellationResults.Problem(EInvoiceProblemSource.Customer, "rejected", null, Says.CustomerRefused, Says.CustomerRefusedStep),
                    Says.RefusedByCustomer);
            case "expired":
                target.Original.Log(Now, Says.NotAnswered, EInvoiceHistoryState.Failed);
                return CancellationResults.Rejected(CancellationResults.Problem(EInvoiceProblemSource.Customer, "expired", null, Says.Expired, Says.ExpiredStep), Says.NotAnswered);
            case "none":
                return CancellationResults.Rejected(CancellationResults.Problem(EInvoiceProblemSource.TaxSystem, "none", null, Says.NoRequest, Says.NoRequestStep));
            default:
                return new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, HistoryText = Says.SatChecking, CheckAgainAfter = CancellationVerifyingEvery };
        }
    }

    // The acuse is the SAT's own receipt for the request; Facturapi has none for a CFDI cancelled outside it, and that doesn't hold the cancellation up.
    private async Task<(EInvoiceReceipt? Acuse, string? Unreachable)> CancellationAcuseAsync(FacturapiClient client, string id, string number,
        CancellationToken cancellationToken)
    {
        FacturapiAnswer answer;
        try
        {
            answer = await client.GetAsync("/invoices/" + Uri.EscapeDataString(id) + "/cancellation_receipt/xml", cancellationToken);
        }
        catch (FacturapiUnreachableException ex)
        {
            return (null, ex.Message);
        }
        if (answer.Passing || answer.Code == "invoice_cancellation_service_unavailable")
            return (null, $"Facturapi answered {(int)answer.Status} for the acuse of invoice {id}.");
        if (!answer.Ok || answer.Body.Length == 0)
            return (null, null);
        var receipt = new EInvoiceReceipt { At = Now, Kind = CfdiCancellation.AcuseKind, FileName = SafeFileName.Create(number, "CFDI") + "-acuse.xml", Content = answer.Body };
        return (receipt, null);
    }

    private void CancellationSent(CancellationTarget target, EInvoiceRecord record, CfdiCancellationRequest request)
    {
        record.Ids.FacturapiId = request.InvoiceId;
        record.Log(Now, FacturapiMessages.CancelRequested);
        target.Original.Log(Now, FacturapiMessages.CancelRequested);
    }

    private static EInvoiceRouteResult? CancellationPassing(FacturapiAnswer answer) =>
        answer.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
            ? CancellationResults.Wait(FacturapiMessages.KeyRefused, $"Facturapi answered {(int)answer.Status}.")
            : answer.Passing || answer.Code == "invoice_cancellation_service_unavailable"
                ? CancellationResults.Retry($"Facturapi answered {(int)answer.Status}.")
                : null;

    private static EInvoiceProblem CancellationRefusal(FacturapiAnswer answer)
    {
        var errors = answer.Errors;
        var codes = errors.Select(e => e.Code).Append(answer.Code).OfType<string>().ToList();
        var (meaning, step) = codes.Any(c => c is "invoice_not_cancelable" or "invoice_not_cancelable_by_sat" or "invoice_cancellation_not_allowed") ? (Says.NotCancelable, Says.NotCancelableStep)
            : codes.Contains("invoice_cancellation_rfc_mismatch") ? (Says.OtherRfc, Says.OtherRfcStep)
            : answer.Status == HttpStatusCode.NotFound || codes.Any(c => c.EndsWith("not_found", StringComparison.Ordinal)) ? (Says.NotFound, Says.NotFoundStep)
            : (Says.Refused, Says.RefusedStep);
        var text = errors.Count == 0 ? null : string.Join(" ", errors.Select(e => e.Message));
        return CancellationResults.Problem(EInvoiceProblemSource.TaxSystem, answer.Code ?? ((int)answer.Status).ToString(System.Globalization.CultureInfo.InvariantCulture),
            text, meaning, step);
    }

    private EInvoiceReceipt CopyOfAcuse(EInvoiceReceipt receipt) =>
        new() { At = Now, Kind = receipt.Kind, FileName = receipt.FileName, Content = receipt.Content, Summary = receipt.Summary };

    private sealed record CancellationTarget(CorrectionNote Note, Invoice Invoice, EInvoiceRecord Original);
}

/// <summary>The answers the cancellation calls give the outbox.</summary>
internal static class CancellationResults
{
    public static EInvoiceRouteResult Wait(string text, string error) =>
        new() { Status = EInvoiceStatus.WaitingToSend, TryAgain = true, HistoryText = text, Error = error };

    public static EInvoiceRouteResult Retry(string error) =>
        new() { Status = EInvoiceStatus.WaitingToSend, TryAgain = true, HistoryText = Says.CouldNotReach, Error = error };

    public static EInvoiceRouteResult Rejected(EInvoiceProblem problem, string? historyText = null) =>
        new() { Status = EInvoiceStatus.Rejected, Problems = [problem], HistoryText = historyText };

    public static EInvoiceProblem Problem(EInvoiceProblemSource source, string code, string? systemText, string meaning, string step) => new()
    {
        Source = source, Code = code, SystemText = systemText, Meaning = meaning, WhatToDo = [step]
    };
}
