using System.Text;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;

namespace ArgoBooks.Core.EInvoicing.Saudi;

/// <summary>Clears tax invoices and reports simplified ones through Fatoora with the unit's production certificate.</summary>
public sealed class ZatcaRoute(EInvoiceRouteContext context) : IEInvoiceRoute
{
    private SaudiEInvoiceSettings Settings => (SaudiEInvoiceSettings)context.Settings;

    private ZatcaApi Api => new(context.Http, Settings.Environment);

    public Task<EInvoiceConnectionResult> TestConnectionAsync(CancellationToken cancellationToken)
    {
        var now = context.Clock.GetUtcNow().UtcDateTime;
        var ok = Settings.Certificate != null && context.Credentials.ZatcaSecret != null && context.Credentials.ZatcaPrivateKey != null
                 && Settings.CertificateValidUntil is { } until && until > now;
        return Task.FromResult(new EInvoiceConnectionResult
        {
            Ok = ok,
            Summary = ok ? CertificateValid : NotConnected,
            Environment = Settings.Environment,
            ValidUntil = Settings.CertificateValidUntil
        });
    }

    public async Task<EInvoiceRouteResult> SendAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        if (record.Zatca is not { } track || Settings.Certificate is not { } certificate || context.Credentials.ZatcaSecret is not { } secret)
            return EInvoiceRouteResult.Retry(NotConnected);

        var xml = Encoding.UTF8.GetString(submission.File.Content);
        var token = ZatcaApi.TokenOf(certificate);
        var uuid = record.Ids.Uuid ?? string.Empty;
        var clearance = track.Flow == ZatcaFlow.Clearance;
        ZatcaDocumentAnswer answer;
        try
        {
            answer = clearance
                ? await Api.ClearAsync(token, secret, track.Hash, uuid, xml, cancellationToken)
                : await Api.ReportAsync(token, secret, track.Hash, uuid, xml, cancellationToken);
            // With clearance switched off, ZATCA takes tax invoices through reporting and adds no stamp of its own.
            if (clearance && answer.ClearanceOff)
            {
                answer = await Api.ReportAsync(token, secret, track.Hash, uuid, xml, cancellationToken);
                clearance = false;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            track.FailedAttempts.Add(context.Clock.GetUtcNow().UtcDateTime);
            return EInvoiceRouteResult.Retry(ex.Message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // A send cut short may still have reached ZATCA, so the next one knows a duplicate answer is its own document.
            track.FailedAttempts.Add(context.Clock.GetUtcNow().UtcDateTime);
            throw;
        }

        if (answer.NotReceived)
        {
            track.FailedAttempts.Add(context.Clock.GetUtcNow().UtcDateTime);
            return EInvoiceRouteResult.Retry($"ZATCA answered HTTP {(int)answer.Http}.");
        }
        if ((int)answer.Http == 401)
            return new EInvoiceRouteResult
            {
                Status = EInvoiceStatus.WaitingToSend, TryAgain = true, Error = "ZATCA refused the unit's certificate (HTTP 401).",
                HistoryText = CertificateRefused
            };

        track.Warnings = answer.Warnings.Select(w => new ZatcaWarning { Code = w.Code ?? string.Empty, Meaning = w.Message ?? string.Empty }).ToList();
        // After a try whose answer was lost, ZATCA's duplicate answer means it took the document the first time.
        var tookEarlier = answer.Duplicate && (record.Offline || track.FailedAttempts.Count > 0);
        if (!answer.Accepted && !tookEarlier)
            return new EInvoiceRouteResult
            {
                Status = EInvoiceStatus.Rejected,
                HistoryText = track.Flow == ZatcaFlow.Clearance ? RejectedClearance : RejectedReport,
                Problems = answer.Errors.Count > 0
                    ? answer.Errors.Select(ZatcaMessages.Problem).ToList()
                    : [ZatcaMessages.Problem(new ZatcaMessage { Code = $"HTTP {(int)answer.Http}", Message = answer.ClearanceStatus ?? answer.ReportingStatus })]
            };

        var result = new EInvoiceRouteResult
        {
            Status = EInvoiceStatus.Accepted,
            HistoryText = clearance ? Cleared : track.Flow == ZatcaFlow.Clearance ? ReportedWithClearanceOff : Reported
        };
        if (clearance && answer.ClearedInvoice is { Length: > 0 } cleared)
        {
            var bytes = Convert.FromBase64String(cleared);
            var receipt = record.FileName ?? "cleared.xml";
            result.Receipts.Add(new EInvoiceReceipt
            {
                At = context.Clock.GetUtcNow().UtcDateTime, Kind = ClearedKind, FileName = receipt, Content = bytes, Summary = Cleared
            });
            // The customer's copy prints the QR code ZATCA put in the cleared XML, not the one the unit made.
            if (Qr(bytes) is { } qr)
                result = new EInvoiceRouteResult
                {
                    Status = result.Status, HistoryText = result.HistoryText, Receipts = result.Receipts,
                    Ids = new EInvoiceIdentifiers { QrUrl = qr }
                };
        }
        return result;
    }

    /// <summary>ZATCA answers each document at once, so a poll only repeats what is known.</summary>
    public Task<EInvoiceRouteResult> PollAsync(EInvoiceSubmission submission, CancellationToken cancellationToken) =>
        SendAsync(submission, cancellationToken);

    public Task<IReadOnlyList<IncomingEInvoice>> FetchIncomingAsync(DateTime since, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<IncomingEInvoice>>([]);

    /// <summary>The cleared XML ZATCA returned, which the customer gets, or null before clearance.</summary>
    public static byte[]? ClearedXml(EInvoiceRecord record) => record.Receipts.LastOrDefault(r => r.Kind == ClearedKind)?.Content;

    /// <summary>The QR code in a signed or cleared document.</summary>
    public static string? Qr(byte[] xml)
    {
        try
        {
            var root = XDocument.Parse(Encoding.UTF8.GetString(xml)).Root;
            return root?.Elements(ZatcaXml.Cac + "AdditionalDocumentReference")
                .FirstOrDefault(e => e.Element(ZatcaXml.Cbc + "ID")?.Value.Trim() == "QR")
                ?.Descendants(ZatcaXml.Cbc + "EmbeddedDocumentBinaryObject").FirstOrDefault()?.Value.Trim();
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }

    public const string ClearedKind = "zatca-cleared";

    // The history lines are constants because the details window translates them when it shows them, and the translation tool reads constants.
    public const string Cleared = "Cleared by ZATCA";
    public const string Reported = "Reported to ZATCA";
    public const string ReportedWithClearanceOff = "ZATCA had clearance switched off, so the tax invoice was reported instead";
    public const string RejectedClearance = "Rejected by ZATCA";
    public const string RejectedReport = "ZATCA rejected the report";
    public const string CertificateRefused = "ZATCA refused this unit's certificate. Renew it in Settings, E-invoicing.";
    public const string CertificateValid = "This unit's certificate from ZATCA is valid.";
    public const string NotConnected = "This computer isn't connected to ZATCA.";
}
