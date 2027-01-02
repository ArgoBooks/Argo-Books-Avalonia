using System.Net;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Brazil;

namespace ArgoBooks.Core.EInvoicing.Brazilian;

/// <summary>
/// Sends each signed DPS to the Sefin Nacional, which answers at once with the NFS-e or the rules it broke. A send that got no answer
/// is looked up by its DPS id before it goes again, so one DPS never makes two notes.
/// </summary>
public sealed class NfseRoute(EInvoiceRouteContext context) : IEInvoiceRoute
{
    /// <summary>The kinds the NFS-e, the signed DPS and the cancellation event are kept under on the record.</summary>
    public const string NfseReceipt = "NFS-e";
    public const string DpsReceipt = "DPS";
    public const string EventReceipt = "Evento";

    private static readonly TimeSpan LookupAgainAfter = TimeSpan.FromMinutes(2);

    private CompanyData Data => context.Company;
    private DateTime Now => context.Clock.GetUtcNow().UtcDateTime;

    public async Task<EInvoiceConnectionResult> TestConnectionAsync(CancellationToken cancellationToken)
    {
        var city = BrazilCompany.Nfse(Data)?.MunicipalityCode;
        if (!BrazilModule.IsValidCnpj(BrazilCompany.Cnpj(Data)))
            return new EInvoiceConnectionResult { Summary = NfseMessages.OwnCnpjWrong };
        if (NfseClient.Certificate(context.Credentials) is not { } certificate || NfseClient.For(context) is not { } client)
            return new EInvoiceConnectionResult { Summary = BrazilModule.CertificateMissing };
        if (BrazilCities.Find(city) == null)
            return new EInvoiceConnectionResult { Summary = BrazilModule.CityMissing, ValidUntil = certificate.ValidTo };

        NfseAnswer answer;
        try
        {
            answer = await client.AgreementAsync(city!, cancellationToken);
        }
        catch (NfseTransportException)
        {
            return new EInvoiceConnectionResult { Summary = DidNotAnswer, ValidUntil = certificate.ValidTo };
        }
        if (answer.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return new EInvoiceConnectionResult { Summary = AccessRefused, ValidUntil = certificate.ValidTo };
        if (answer.Status == HttpStatusCode.NotFound)
            return new EInvoiceConnectionResult { Summary = NfseMessages.CityNotInSystem, ValidUntil = certificate.ValidTo };
        if (!answer.Ok)
            return new EInvoiceConnectionResult
            {
                Summary = answer.Errors.Count > 0 ? NfseMessages.Problem(answer.Errors[0]).Meaning : DidNotAnswer,
                ValidUntil = certificate.ValidTo
            };
        var production = context.Settings.Environment == EInvoiceEnvironment.Production;
        return new EInvoiceConnectionResult
        {
            Ok = true, Environment = context.Settings.Environment, ValidUntil = certificate.ValidTo,
            Summary = production ? ConnectedProduction : ConnectedTest
        };
    }

    public Task<EInvoiceRouteResult> SendAsync(EInvoiceSubmission submission, CancellationToken cancellationToken) =>
        BrazilModule.KindOf(Data, submission.Document) == NfseKind.Cancellation
            ? SendCancellationAsync(submission, cancellationToken)
            : SendDpsAsync(submission, cancellationToken);

    // A DPS whose answer never came is looked up by its id, since sending it again would only be refused as already used (E0014).
    public Task<EInvoiceRouteResult> PollAsync(EInvoiceSubmission submission, CancellationToken cancellationToken) =>
        BrazilModule.KindOf(Data, submission.Document) == NfseKind.Cancellation
            ? SendCancellationAsync(submission, cancellationToken)
            : LookUpAsync(submission, sendIfMissing: true, cancellationToken);

    public Task<IReadOnlyList<IncomingEInvoice>> FetchIncomingAsync(DateTime since, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<IncomingEInvoice>>([]);

    public Task<EInvoiceRouteResult> FollowUpAsync(EInvoiceSubmission submission, string followUp, CancellationToken cancellationToken) =>
        Task.FromResult(new EInvoiceRouteResult { Status = submission.Record.Status });

    private async Task<EInvoiceRouteResult> SendDpsAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        if (record.Ids.NfseKey is { Length: 50 } && record.Status == EInvoiceStatus.Accepted)
            return new EInvoiceRouteResult { Status = EInvoiceStatus.Accepted };
        if (NfseClient.For(context) is not { } client)
            return Waiting(BrazilModule.CertificateMissing);
        // A send that went out before may have made its NFS-e, so it is looked up before going again.
        if (record.SentAt != null && record.Ids.DpsId != null)
            return await LookUpAsync(submission, sendIfMissing: true, cancellationToken);

        NfseAnswer answer;
        try
        {
            answer = await client.SendDpsAsync(Encoding.UTF8.GetString(record.File ?? []), cancellationToken);
        }
        catch (NfseTransportException ex)
        {
            return new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, CheckAgainAfter = LookupAgainAfter, HistoryText = NoAnswerYet, Error = ex.Message };
        }
        if (answer.Errors.Any(e => e.Code is NfseMessages.AlreadyIssued or NfseMessages.IdAlreadyUsed))
            return await LookUpAsync(submission, sendIfMissing: false, cancellationToken);
        return await ResultAsync(client, submission, answer, cancellationToken);
    }

    /// <summary>Finds the NFS-e made from the record's DPS; sends the DPS when none was made and <paramref name="sendIfMissing"/> says so.</summary>
    private async Task<EInvoiceRouteResult> LookUpAsync(EInvoiceSubmission submission, bool sendIfMissing, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        if (NfseClient.For(context) is not { } client)
            return Waiting(BrazilModule.CertificateMissing);
        if (record.Ids.DpsId is not { Length: 45 } dpsId)
            return Waiting(NoAnswerYet);
        NfseAnswer found;
        try
        {
            // The /dps route takes the id without its "DPS" prefix.
            found = await client.DpsAsync(dpsId[3..], cancellationToken);
        }
        catch (NfseTransportException ex)
        {
            return new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, CheckAgainAfter = LookupAgainAfter, HistoryText = NoAnswerYet, Error = ex.Message };
        }
        if (found.Status == HttpStatusCode.NotFound)
        {
            if (!sendIfMissing)
                return Waiting(NoAnswerYet);
            record.SentAt = null;
            return await SendDpsAsync(submission, cancellationToken);
        }
        // Any other refusal of the lookup won't change by asking again, so the invoice shows it instead of waiting.
        if ((int)found.Status is >= 400 and < 500)
            return Rejected(found.Errors.Count > 0 ? found : found with { Errors = [new NfseMessage($"HTTP {(int)found.Status}", string.Empty, null)] });
        return await ResultAsync(client, submission, found, cancellationToken);
    }

    private async Task<EInvoiceRouteResult> ResultAsync(NfseClient client, EInvoiceSubmission submission, NfseAnswer answer, CancellationToken cancellationToken)
    {
        if (answer.Errors.Count > 0)
            return Rejected(answer);
        var xml = answer.Xml;
        if (xml == null && answer.Key is { Length: 50 } key)
        {
            try
            {
                xml = (await client.NfseAsync(key, cancellationToken)).Xml;
            }
            catch (NfseTransportException ex)
            {
                return new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, CheckAgainAfter = LookupAgainAfter, HistoryText = NoAnswerYet, Error = ex.Message };
            }
        }
        if (xml == null || NfseXml.ReadNfse(xml) is not { } nfse)
            return new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, CheckAgainAfter = LookupAgainAfter, HistoryText = NoAnswerYet };
        return Issued(submission, nfse, xml);
    }

    /// <summary>Keeps the NFS-e as the record's file, the signed DPS as a receipt, and marks the note a substitute replaces.</summary>
    private EInvoiceRouteResult Issued(EInvoiceSubmission submission, NfseIssued nfse, string xml)
    {
        var record = submission.Record;
        var now = Now;
        if (record.File is { Length: > 0 } dps && !record.Receipts.Any(r => r.Kind == DpsReceipt))
            record.Receipts.Add(new EInvoiceReceipt { At = now, Kind = DpsReceipt, FileName = record.FileName ?? $"{record.Ids.DpsId}.xml", Content = dps });
        record.File = new UTF8Encoding(false).GetBytes(xml);
        record.FileName = $"NFSe_{nfse.Key}.xml";

        if (CorrectionNotes.All(Data).FirstOrDefault(n => n.Id == submission.DocumentId) is { } note
            && Data.GetInvoice(note.InvoiceId)?.EInvoice is { } original)
        {
            original.Ids.NfseReplacedBy = nfse.Key;
            original.Log(now, string.Format(Replaced, nfse.Number));
        }
        return new EInvoiceRouteResult
        {
            Status = EInvoiceStatus.Accepted,
            HistoryText = string.Format(IssuedText, nfse.Number),
            Ids = new EInvoiceIdentifiers
            {
                NfseKey = nfse.Key, NfseNumber = nfse.Number, DpsId = nfse.DpsId ?? record.Ids.DpsId, QrUrl = NfseKeys.PublicLookupUrl(nfse.Key)
            }
        };
    }

    private async Task<EInvoiceRouteResult> SendCancellationAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        if (record.Status == EInvoiceStatus.Accepted)
            return new EInvoiceRouteResult { Status = EInvoiceStatus.Accepted };
        if (NfseClient.For(context) is not { } client)
            return Waiting(BrazilModule.CertificateMissing);
        if (record.Ids.NfseKey is not { Length: 50 } key)
            return new EInvoiceRouteResult { Status = EInvoiceStatus.Rejected, Problems = [NfseMessages.Problem(new NfseMessage("ARGO-BR-KEY", BrazilModule.NotIssued, null))] };
        // A request that went out before may have been registered, so it is looked up before it goes again.
        if (record.SentAt != null && await RegisteredAsync(client, submission, key, cancellationToken) is { } earlier)
            return earlier;

        NfseAnswer answer;
        try
        {
            answer = await client.SendEventAsync(key, Encoding.UTF8.GetString(record.File ?? []), cancellationToken);
        }
        catch (NfseTransportException ex)
        {
            return new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, CheckAgainAfter = LookupAgainAfter, HistoryText = NoAnswerYet, Error = ex.Message };
        }
        // Refused as already there means an earlier request may have got through without its answer reaching Argo.
        if (answer.Errors.Any(e => e.Code is NfseMessages.EventAlreadyLinked or NfseMessages.IdAlreadyUsed)
            && await RegisteredAsync(client, submission, key, cancellationToken) is { } registered)
            return registered;
        if (answer.Errors.Count > 0)
            return Rejected(answer, CancellationRefused);
        return Registered(submission, key, answer.Xml);
    }

    /// <summary>Looks for the cancellation event on the NFS-e: the registered result when it is there, a wait when the lookup got no answer, or null when it isn't.</summary>
    private async Task<EInvoiceRouteResult?> RegisteredAsync(NfseClient client, EInvoiceSubmission submission, string key, CancellationToken cancellationToken)
    {
        NfseAnswer found;
        try
        {
            found = await client.EventAsync(key, NfseXml.CancellationEvent, cancellationToken);
        }
        catch (NfseTransportException ex)
        {
            return new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, CheckAgainAfter = LookupAgainAfter, HistoryText = NoAnswerYet, Error = ex.Message };
        }
        return found.Ok ? Registered(submission, key, found.Xml) : null;
    }

    /// <summary>Keeps the registered event as a receipt and marks the cancelled note.</summary>
    private EInvoiceRouteResult Registered(EInvoiceSubmission submission, string key, string? eventXml)
    {
        var record = submission.Record;
        var now = Now;
        if (eventXml != null)
            record.Receipts.Add(new EInvoiceReceipt { At = now, Kind = EventReceipt, FileName = $"Evento_{key}_{NfseXml.CancellationEvent}.xml", Content = new UTF8Encoding(false).GetBytes(eventXml) });
        if (CorrectionNotes.All(Data).FirstOrDefault(n => n.Id == submission.DocumentId) is { } note
            && Data.GetInvoice(note.InvoiceId)?.EInvoice is { } original)
        {
            original.Ids.NfseCancelledAt = now;
            original.Log(now, CancellationRegistered);
        }
        return new EInvoiceRouteResult { Status = EInvoiceStatus.Accepted, HistoryText = CancellationRegistered, Ids = new EInvoiceIdentifiers { NfseCancelledAt = now } };
    }

    private static EInvoiceRouteResult Rejected(NfseAnswer answer, string? history = null) => new()
    {
        Status = EInvoiceStatus.Rejected,
        HistoryText = history ?? string.Format(RefusedText, string.Join(", ", answer.Errors.Select(e => e.Code).Where(c => c.Length > 0))),
        Problems = [.. answer.Errors.Select(NfseMessages.Problem)]
    };

    private static EInvoiceRouteResult Waiting(string why) =>
        new() { Status = EInvoiceStatus.WaitingToSend, TryAgain = true, HistoryText = why, Error = why };

    // The texts are constants because the windows translate them when they show them, and the translation tool reads constants.
    public const string ConnectedProduction = "Connected to the Sefin Nacional with your e-CNPJ certificate. NFS-e issued now have legal effect.";
    public const string ConnectedTest = "Connected to the Sefin Nacional's test environment (produção restrita) with your e-CNPJ certificate. Notes issued there have no legal effect.";
    public const string DidNotAnswer = "The Sefin Nacional didn't answer. Try again in a few minutes.";
    public const string AccessRefused = "The Sefin Nacional refused the certificate. Check that it is your company's e-CNPJ and that API access is granted in the Painel do Contribuinte of the national NFS-e portal.";
    public const string NoAnswerYet = "Sent to the Sefin Nacional, waiting for its answer";
    public const string IssuedText = "NFS-e nº {0} issued by the Sefin Nacional";
    public const string RefusedText = "Refused by the Sefin Nacional, rule {0}";
    public const string Replaced = "Replaced by NFS-e nº {0}";
    public const string CancellationRegistered = "Cancellation registered by the Sefin Nacional";
    public const string CancellationRefused = "Cancellation refused by the Sefin Nacional";
}
