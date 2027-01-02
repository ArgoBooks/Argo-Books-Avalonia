using System.Text.Json.Nodes;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;

namespace ArgoBooks.Core.EInvoicing.Mexican;

public sealed partial class FacturapiRoute
{
    // A 202 means the SAT is slow; Facturapi tries again every 10 minutes and then marks the CFDI valid or failed.
    private static readonly TimeSpan StampRetryEvery = TimeSpan.FromMinutes(10);

    private static readonly HashSet<string> ReceiverCodes =
        ["legal_name_mismatch", "tax_address_zip_mismatch", "tax_id_not_found", "tax_system_not_allowed_for_tax_id", "tax_system_not_in_catalog"];

    private static readonly HashSet<string> KeyCodes =
    [
        "api_key_invalid", "api_key_not_allowed", "unauthorized", "missing_credentials", "live_api_key_required", "organization_incomplete",
        "subscription_required", "subscription_live_access_required"
    ];

    private async Task<EInvoiceRouteResult> SendComplementAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        // A complement Facturapi already holds is followed up and never posted again, so it can't be stamped twice.
        if (submission.Record.Ids.FacturapiId is { Length: > 0 })
            return await PollComplementAsync(submission, cancellationToken);
        if (Key is not { } key)
            return NoKey();

        var client = new FacturapiClient(context.Http, key);
        try
        {
            var answer = await client.PostRawAsync("/invoices", submission.File.Content, cancellationToken);
            if (answer.Code == "idempotency_key_in_use")
                return await FindComplementAsync(client, submission, cancellationToken);
            if (answer.Passing)
                return EInvoiceRouteResult.Retry($"Facturapi answered {(int)answer.Status}.");
            if (!answer.Ok)
                return Refused(answer);
            return await ReadComplementAsync(client, submission, answer.Json, cancellationToken);
        }
        catch (FacturapiUnreachableException ex)
        {
            return EInvoiceRouteResult.Retry(ex.Message);
        }
    }

    private async Task<EInvoiceRouteResult> PollComplementAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        // Facturapi may already hold this complement, so a missing key waits for the key rather than calling it refused.
        if (Key is not { } key)
            return EInvoiceRouteResult.Retry("There is no Facturapi key to ask about the payment complement with.");
        var client = new FacturapiClient(context.Http, key);
        try
        {
            if (submission.Record.Ids.FacturapiId is not { Length: > 0 } id)
                return await FindComplementAsync(client, submission, cancellationToken);
            var answer = await client.GetAsync("/invoices/" + Uri.EscapeDataString(id), cancellationToken);
            if (answer.Passing)
                return EInvoiceRouteResult.Retry($"Facturapi answered {(int)answer.Status}.");
            if (!answer.Ok)
                return Refused(answer);
            return await ReadComplementAsync(client, submission, answer.Json, cancellationToken);
        }
        catch (FacturapiUnreachableException ex)
        {
            return EInvoiceRouteResult.Retry(ex.Message);
        }
    }

    // Facturapi doesn't repeat its first answer to a key it has seen, so the complement is looked up by the external_id it was posted with.
    private async Task<EInvoiceRouteResult> FindComplementAsync(FacturapiClient client, EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        if (CfdiComplement.KeyOf(submission.File.Content) is not { } key)
            return EInvoiceRouteResult.Retry("The payment complement has no idempotency key.");
        var answer = await client.GetAsync("/invoices?type=P&external_id=" + Uri.EscapeDataString(key), cancellationToken);
        if (answer.Passing)
            return EInvoiceRouteResult.Retry($"Facturapi answered {(int)answer.Status}.");
        if (!answer.Ok)
            return Refused(answer);
        return answer.Json?["data"] is JsonArray { Count: > 0 } found
            ? await ReadComplementAsync(client, submission, found[0], cancellationToken)
            : EInvoiceRouteResult.Retry("Facturapi is still working on a payment complement with this key.");
    }

    private async Task<EInvoiceRouteResult> ReadComplementAsync(FacturapiClient client, EInvoiceSubmission submission, JsonNode? cfdi, CancellationToken cancellationToken)
    {
        var id = FacturapiAnswer.Text(cfdi?["id"]);
        var ids = new EInvoiceIdentifiers { FacturapiId = id };
        switch (FacturapiAnswer.Text(cfdi?["status"]))
        {
            case "valid" when id != null && FacturapiAnswer.Text(cfdi!["uuid"]) is { Length: > 0 } uuid:
                FacturapiAnswer xml;
                try
                {
                    xml = await client.GetAsync("/invoices/" + Uri.EscapeDataString(id) + "/xml", cancellationToken);
                }
                catch (FacturapiUnreachableException)
                {
                    return new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, Ids = ids, CheckAgainAfter = TimeSpan.FromMinutes(1) };
                }
                if (!xml.Ok || xml.Body.Length == 0)
                    return new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, Ids = ids, CheckAgainAfter = TimeSpan.FromMinutes(1) };

                ids.Uuid = uuid;
                ids.SatCertificateNumber = FacturapiAnswer.Text(cfdi["stamp"]?["sat_cert_number"]);
                ids.QrUrl = FacturapiAnswer.Text(cfdi["verification_url"]);
                LogOnPaidInvoices(submission);
                return new EInvoiceRouteResult
                {
                    Status = EInvoiceStatus.Accepted,
                    Ids = ids,
                    HistoryText = FacturapiMessages.PaymentComplementStamped,
                    Receipts = [new EInvoiceReceipt { At = Now, Kind = CfdiComplement.ReceiptKind, FileName = uuid + ".xml", Content = xml.Body }]
                };
            case "pending":
                return new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, Ids = ids, CheckAgainAfter = StampRetryEvery };
            case "failed":
                return Rejected(ids, MexicoComplements.Problem(EInvoiceProblemSource.TaxSystem, "failed", MexicoComplements.FailedMeaning,
                    MexicoComplements.SaveAgainStep));
            case "canceled":
                return Rejected(ids, MexicoComplements.Problem(EInvoiceProblemSource.TaxSystem, "canceled", MexicoComplements.CancelledElsewhereMeaning,
                    MexicoComplements.SaveAgainStep));
            default:
                return EInvoiceRouteResult.Retry("Facturapi gave the payment complement no status Argo knows.");
        }
    }

    // The stamped complement shows in each paid invoice's history too, as the e-invoice window lists it.
    private void LogOnPaidInvoices(EInvoiceSubmission submission)
    {
        var uuids = CfdiComplement.UuidsIn(submission.File.Content).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var invoice in context.Company.Invoices)
        {
            if (invoice.EInvoice is { Ids.Uuid: { } uuid } record && uuids.Contains(uuid))
                record.Log(Now, FacturapiMessages.PaymentComplementStamped);
        }
    }

    /// <summary>Asks Facturapi to cancel a stamped payment complement with motive 02, reporting one already cancelled or waiting as it stands.</summary>
    public async Task<ComplementCancelResult> CancelComplementAsync(EInvoiceRecord record, CancellationToken cancellationToken)
    {
        if (Key is not { } key)
            return new ComplementCancelResult(ComplementCancelOutcome.Refused, MexicoComplements.NoKeyMeaning);
        if (record.Ids.FacturapiId is not { Length: > 0 } id)
            return new ComplementCancelResult(ComplementCancelOutcome.Refused, MexicoComplements.NotWithFacturapi);

        var client = new FacturapiClient(context.Http, key);
        var path = "/invoices/" + Uri.EscapeDataString(id);
        try
        {
            var current = await client.GetAsync(path, cancellationToken);
            if (current.Passing)
                return new ComplementCancelResult(ComplementCancelOutcome.Unreachable);
            if (current.Ok && CancelState(current.Json) is { } known)
                return known;

            var answer = await client.DeleteAsync(path + "?motive=" + MexicoComplements.CancelMotive, cancellationToken);
            if (answer.Passing)
                return new ComplementCancelResult(ComplementCancelOutcome.Unreachable);
            if (!answer.Ok)
                return new ComplementCancelResult(ComplementCancelOutcome.Refused, answer.Errors.FirstOrDefault()?.Message ?? answer.Code);
            return CancelState(answer.Json) ?? new ComplementCancelResult(ComplementCancelOutcome.Refused, MexicoComplements.NotCancelled);
        }
        catch (FacturapiUnreachableException)
        {
            return new ComplementCancelResult(ComplementCancelOutcome.Unreachable);
        }
    }

    private static ComplementCancelResult? CancelState(JsonNode? cfdi) =>
        FacturapiAnswer.Text(cfdi?["status"]) == "canceled" ? new ComplementCancelResult(ComplementCancelOutcome.Cancelled)
        : FacturapiAnswer.Text(cfdi?["cancellation_status"]) is "pending" or "verifying" ? new ComplementCancelResult(ComplementCancelOutcome.WaitingForCustomer)
        : null;

    private static EInvoiceRouteResult NoKey() => new()
    {
        Status = EInvoiceStatus.Rejected,
        HistoryText = EInvoiceResults.StoppedByChecks,
        Problems = [MexicoComplements.Problem(EInvoiceProblemSource.Check, "ARGO-MX-KEY", MexicoComplements.NoKeyMeaning, MexicoComplements.NoKeyStep,
            EInvoiceFieldTarget.Settings)]
    };

    private static EInvoiceRouteResult Rejected(EInvoiceIdentifiers ids, EInvoiceProblem problem) =>
        new() { Status = EInvoiceStatus.Rejected, Ids = ids, Problems = [problem] };

    // Each detail Facturapi gives becomes a problem with its own words, pointed at the customer or the key when its code names one.
    private static EInvoiceRouteResult Refused(FacturapiAnswer answer)
    {
        var errors = answer.Errors.Count > 0 ? answer.Errors : [new FacturapiError(answer.Code, null, $"HTTP {(int)answer.Status}")];
        return new EInvoiceRouteResult
        {
            Status = EInvoiceStatus.Rejected,
            Problems = [.. errors.Select(error =>
            {
                var code = error.Code ?? answer.Code ?? ((int)answer.Status).ToString(System.Globalization.CultureInfo.InvariantCulture);
                var (meaning, step, target) = ReceiverCodes.Contains(code) || ReceiverCodes.Contains(answer.Code ?? string.Empty)
                    ? (MexicoComplements.ReceiverMeaning, MexicoComplements.ReceiverStep, EInvoiceFieldTarget.Customer)
                    : KeyCodes.Contains(code) || KeyCodes.Contains(answer.Code ?? string.Empty) || answer.Status == System.Net.HttpStatusCode.Unauthorized
                        ? (FacturapiMessages.KeyRefused, MexicoComplements.SaveAgainStep, EInvoiceFieldTarget.Settings)
                        : (MexicoComplements.RefusedMeaning, MexicoComplements.RefusedStep, (EInvoiceFieldTarget?)null);
                return MexicoComplements.Problem(EInvoiceProblemSource.TaxSystem, code, meaning, step, target, error.Message);
            })]
        };
    }
}
