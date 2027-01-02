using System.Text;
using System.Xml.Linq;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Services.Spain;

namespace ArgoBooks.Core.EInvoicing.Spanish;

/// <summary>
/// Sends the company's waiting VERI*FACTU records to the AEAT in the order they were made, up to 1,000 at a time and no sooner than
/// the pause the AEAT asked for after the last send. Each document's answer is read from its own record on the chain.
/// </summary>
public sealed class VerifactuRoute(EInvoiceRouteContext context) : IEInvoiceRoute
{
    /// <summary>The follow-up that sends an invoice's cancellation record (RegistroAnulacion).</summary>
    public const string CancellationFollowUp = "anulacion";

    /// <summary>The kind the AEAT's answer line is kept under on the record.</summary>
    public const string ReceiptKind = "CSV";

    private CompanyData Data => context.Company;
    private SpainEInvoiceSettings? Settings => context.Settings as SpainEInvoiceSettings;
    private DateTime Now => context.Clock.GetUtcNow().UtcDateTime;

    public async Task<EInvoiceConnectionResult> TestConnectionAsync(CancellationToken cancellationToken)
    {
        if (SpainCompany.Nif(Data) is not { } nif || !SpainCompany.IsValidNif(nif))
            return new EInvoiceConnectionResult { Summary = SpainModule.NifMissing };
        if (VerifactuClient.Certificate(context.Credentials) is not { } certificate || VerifactuClient.For(context) is not { } client)
            return new EInvoiceConnectionResult { Summary = SpainModule.CertificateMissing };

        var month = TimeZoneInfo.ConvertTime(context.Clock.GetUtcNow(), SpainModule.MadridZone()).DateTime;
        XDocument answer;
        try
        {
            answer = await client.PostAsync(VerifactuXml.Query(SpainModule.IssuerName(Data), nif, month.Year, month.Month), cancellationToken);
        }
        catch (VerifactuTransportException)
        {
            return new EInvoiceConnectionResult { Summary = AeatDidNotAnswer, ValidUntil = certificate.ValidTo };
        }
        if (VerifactuXml.Fault(answer) is { } fault)
        {
            return new EInvoiceConnectionResult
            {
                Summary = fault.ServerSide ? AeatDidNotAnswer : VerifactuMessages.Problem(VerifactuMessages.CodeInFault(fault.Text), fault.Text).Meaning,
                ValidUntil = certificate.ValidTo
            };
        }
        if (!VerifactuXml.IsQueryAnswer(answer))
            return new EInvoiceConnectionResult { Summary = AeatDidNotAnswer, ValidUntil = certificate.ValidTo };

        var production = context.Settings.Environment == EInvoiceEnvironment.Production;
        return new EInvoiceConnectionResult
        {
            Ok = true, Environment = context.Settings.Environment, ValidUntil = certificate.ValidTo,
            Summary = OtherCopies(answer) ? OtherCopySending : production ? ConnectedProduction : ConnectedTest
        };
    }

    public async Task<EInvoiceRouteResult> SendAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        if (VerifactuChain.Find(Data, submission.Record.Ids.Huella) is not { } link)
            return Missing();
        if (!link.IsAnswered && await SendWaitingAsync(cancellationToken) is { } notSent)
            return notSent;
        return ResultFor(link, cancellation: false);
    }

    public Task<EInvoiceRouteResult> PollAsync(EInvoiceSubmission submission, CancellationToken cancellationToken) =>
        SendAsync(submission, cancellationToken);

    public Task<IReadOnlyList<IncomingEInvoice>> FetchIncomingAsync(DateTime since, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<IncomingEInvoice>>([]);

    /// <summary>Sends the invoice's cancellation record and copies the AEAT's answer onto it; the invoice's own record keeps its status.</summary>
    public async Task<EInvoiceRouteResult> FollowUpAsync(EInvoiceSubmission submission, string followUp, CancellationToken cancellationToken)
    {
        var keep = new EInvoiceRouteResult { Status = submission.Record.Status };
        if (followUp != CancellationFollowUp || Data.GetInvoice(submission.DocumentId)?.Spain?.Cancellation is not { } cancellation)
            return keep;
        if (VerifactuChain.Find(Data, cancellation.Ids.Huella) is not { } link)
            return keep;
        if (!link.IsAnswered && await SendWaitingAsync(cancellationToken) is { } notSent)
            return notSent;

        // The AEAT holds no record to cancel when the invoice's own record was refused, so the cancellation goes again saying so.
        if (link is { Status: VerifactuLinkStatus.Rejected, ErrorCode: "3002", SinRegistroPrevio: false })
        {
            var again = SpainModule.MakeAnulacion(Data, link.Number, link.IssueDate, sinRegistroPrevio: true, rechazoPrevio: null);
            again.DocumentKind = link.DocumentKind;
            again.DocumentId = link.DocumentId;
            VerifactuChain.Append(Data, again);
            SpainModule.Stamp(cancellation, again);
            cancellation.File = SpainModule.File(again).Content;
            cancellation.Log(Now, CancellationSentAgain, EInvoiceHistoryState.Waiting);
            return new EInvoiceRouteResult { Status = submission.Record.Status, CheckAgainAfter = TimeSpan.FromMinutes(1) };
        }

        var result = ResultFor(link, cancellation: true);
        EInvoiceResults.Apply(cancellation, result, Now, link.IssueDate);
        return new EInvoiceRouteResult
        {
            Status = submission.Record.Status,
            HistoryText = result.Status == EInvoiceStatus.Rejected ? CancellationRefused : CancellationAccepted
        };
    }

    /// <summary>Sends every waiting record, oldest first. Returns what to tell the outbox when nothing was answered, or null after an answer.</summary>
    private async Task<EInvoiceRouteResult?> SendWaitingAsync(CancellationToken cancellationToken)
    {
        var now = Now;
        if (Settings?.NextSendAt is { } next && next > now)
            return new EInvoiceRouteResult { Status = EInvoiceStatus.WaitingToSend, TryAgain = true, HistoryText = Pausing, Error = Pausing };
        var waiting = VerifactuChain.Waiting(Data).ToList();
        if (waiting.Count == 0)
            return null;
        if (VerifactuClient.For(context) is not { } client)
            return new EInvoiceRouteResult { Status = EInvoiceStatus.WaitingToSend, TryAgain = true, HistoryText = WaitingForCertificate, Error = SpainModule.CertificateMissing };

        var nif = waiting[0].Nif;
        var batch = waiting.Where(l => l.Nif == nif).Take(VerifactuXml.MaxRecords).ToList();
        // Records that missed their moment because the AEAT or the connection was down go marked as an incident.
        var incident = batch.Any(l => l.Attempts > 0);
        var envelope = VerifactuXml.Envelope(SpainModule.IssuerName(Data), nif, incident, batch.Select(l => XElement.Parse(l.Xml)));
        foreach (var link in batch)
            link.SentAt ??= now;

        XDocument answer;
        try
        {
            answer = await client.PostAsync(envelope, cancellationToken);
        }
        catch (VerifactuTransportException ex)
        {
            return NotAnswered(batch, ex.Message);
        }
        Data.MarkAsModified();

        if (VerifactuXml.Fault(answer) is { } fault)
        {
            var code = VerifactuMessages.CodeInFault(fault.Text);
            if (fault.ServerSide || VerifactuMessages.IsTechnical(code))
                return NotAnswered(batch, "AEAT: " + fault.Text);
            foreach (var link in batch)
                Answer(link, VerifactuLinkStatus.Rejected, null, code, fault.Text, null, now);
            return null;
        }
        if (VerifactuXml.Answer(answer) is not { } parsed)
            return NotAnswered(batch, UnreadableAnswer);

        if (Settings is { } settings)
        {
            settings.WaitSeconds = parsed.WaitSeconds;
            settings.NextSendAt = now.AddSeconds(parsed.WaitSeconds);
        }
        var open = batch.ToList();
        foreach (var line in parsed.Lines)
        {
            var link = open.FirstOrDefault(l => l.Nif == line.Nif && l.Number == line.Number && Verifactu.Date(l.IssueDate) == line.IssueDate
                                                && (l.Kind == VerifactuLinkKind.Anulacion) == line.Cancellation);
            if (link == null)
                continue;
            open.Remove(link);
            Answer(link, StatusOf(line), parsed.Csv, line.Code, line.Text, line.Xml, now);
        }
        foreach (var link in open)
            link.Attempts++;
        return null;
    }

    private static VerifactuLinkStatus StatusOf(VerifactuLineAnswer line) => line.State switch
    {
        "Correcto" => VerifactuLinkStatus.Accepted,
        "AceptadoConErrores" => VerifactuLinkStatus.AcceptedWithErrors,
        // 3000 means an earlier send whose answer never arrived already got the record there.
        _ when line.Code == "3000" && line.DuplicateState == "Correcta" => VerifactuLinkStatus.Accepted,
        _ when line.Code == "3000" && line.DuplicateState == "AceptadaConErrores" => VerifactuLinkStatus.AcceptedWithErrors,
        _ => VerifactuLinkStatus.Rejected
    };

    private static void Answer(VerifactuLink link, VerifactuLinkStatus status, string? csv, string? code, string? text, string? xml, DateTime now)
    {
        link.Status = status;
        link.Csv = csv;
        link.AnsweredAt = now;
        link.ErrorCode = status == VerifactuLinkStatus.Accepted ? null : code;
        link.ErrorText = status == VerifactuLinkStatus.Accepted ? null : text?.Trim();
        link.Answer = xml;
    }

    private EInvoiceRouteResult NotAnswered(List<VerifactuLink> batch, string error)
    {
        foreach (var link in batch)
            link.Attempts++;
        Data.MarkAsModified();
        return EInvoiceRouteResult.Retry(error);
    }

    /// <summary>What the AEAT said about one record, as the outbox copies it onto the document's record.</summary>
    public static EInvoiceRouteResult ResultFor(VerifactuLink link, bool cancellation)
    {
        if (!link.IsAnswered)
            return new EInvoiceRouteResult { Status = EInvoiceStatus.WaitingToSend, TryAgain = true, Error = NotInAnswer };
        var ids = new EInvoiceIdentifiers { Csv = link.Csv, Cancellation = cancellation };
        var receipts = link.Answer == null
            ? new List<EInvoiceReceipt>()
            : [new EInvoiceReceipt { At = link.AnsweredAt ?? link.SentAt ?? link.MadeAt, Kind = ReceiptKind, FileName = "respuesta-aeat.xml",
                Content = Encoding.UTF8.GetBytes(link.Answer), Summary = link.Csv }];
        return link.Status switch
        {
            VerifactuLinkStatus.Accepted => new EInvoiceRouteResult { Status = EInvoiceStatus.Accepted, HistoryText = AcceptedText, Ids = ids, Receipts = receipts },
            VerifactuLinkStatus.AcceptedWithErrors => new EInvoiceRouteResult
            {
                Status = EInvoiceStatus.Accepted, HistoryText = AcceptedWithErrorsText, Ids = ids, Receipts = receipts,
                Problems = [VerifactuMessages.Problem(link.ErrorCode, link.ErrorText)]
            },
            _ => new EInvoiceRouteResult
            {
                Status = EInvoiceStatus.Rejected, HistoryText = RejectedText, Ids = ids, Receipts = receipts,
                Problems = [VerifactuMessages.Problem(link.ErrorCode, link.ErrorText)]
            }
        };
    }

    private static EInvoiceRouteResult Missing() => new()
    {
        Status = EInvoiceStatus.Rejected,
        Problems =
        [
            new EInvoiceProblem
            {
                Source = EInvoiceProblemSource.Check, Code = "ARGO-ES-CHAIN", Meaning = NotOnChain, WhatToDo = [NotOnChainStep]
            }
        ]
    };

    // A record on the AEAT's list that another computer's copy of Argo made, and this file doesn't hold, means two chains.
    private bool OtherCopies(XDocument answer)
    {
        var known = VerifactuChain.Links(Data).Select(l => l.Huella).ToHashSet();
        return VerifactuXml.QueryRecords(answer).Any(r => r.SystemId == Verifactu.SystemId && r.Huella is { } huella && !known.Contains(huella));
    }

    // The texts are constants because the windows translate them when they show them, and the translation tool reads constants.
    public const string ConnectedTest = "Connected to the AEAT's test service with your certificate.";
    public const string ConnectedProduction = "Connected to the AEAT with your certificate.";
    public const string OtherCopySending = "Connected, but the AEAT holds records from another copy of Argo that this company file doesn't have. Send from one computer only, with one company file.";
    public const string AeatDidNotAnswer = "The AEAT didn't answer. Check the internet connection and try again.";
    public const string AcceptedText = "Accepted by the AEAT";
    public const string AcceptedWithErrorsText = "Accepted by the AEAT with errors";
    public const string RejectedText = "Rejected by the AEAT";
    public const string Pausing = "Waiting for the pause the AEAT asks for between sends";
    public const string WaitingForCertificate = "Waiting for the electronic certificate";
    public const string CancellationAccepted = "Cancellation record accepted by the AEAT";
    public const string CancellationRefused = "The AEAT didn't accept the cancellation record";
    public const string CancellationSentAgain = "Cancellation record sent again, marked as having no earlier record at the AEAT";
    public const string UnreadableAnswer = "The AEAT's answer couldn't be read.";
    public const string NotInAnswer = "The AEAT's answer didn't list this record.";
    public const string NotOnChain = "This document's VERI*FACTU record isn't in the company's chain.";
    public const string NotOnChainStep = "Send a corrected record, which makes a new one.";
}
