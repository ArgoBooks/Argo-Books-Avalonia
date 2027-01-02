using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using static ArgoBooks.Core.EInvoicing.Emirati.UaeMessages;

namespace ArgoBooks.Core.EInvoicing.Emirati;

/// <summary>
/// Sends UAE e-invoices through the business's own A-Cube sub-account and follows the three answers that arrive apart:
/// delivery to the buyer's provider, the buyer's reply and the FTA's result, which A-Cube only gives when asked.
/// </summary>
public sealed class UaeRoute(EInvoiceRouteContext context) : IEInvoiceRoute
{
    /// <summary>The follow-up that keeps asking for the FTA result and the buyer's reply after delivery.</summary>
    public const string WatchFollowUp = "acube-watch";

    private static readonly TimeSpan WatchFor = TimeSpan.FromDays(30);
    private static readonly TimeSpan ReportEvery = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan ReplyEvery = TimeSpan.FromHours(6);
    private const int IncomingPage = 100;
    private const int IncomingPages = 10;

    private UaeEInvoiceSettings? Uae => context.Settings as UaeEInvoiceSettings;
    private DateTime Now => context.Clock.GetUtcNow().UtcDateTime;

    private ACubeClient? Client(EInvoiceEnvironment environment) =>
        Uae?.AccountEmail?.Trim() is { Length: > 0 } email && context.Credentials.UaeProviderPassword is { Length: > 0 } password
            ? new ACubeClient(context.Http, email, password, environment, () => Now)
            : null;

    public async Task<EInvoiceConnectionResult> TestConnectionAsync(CancellationToken cancellationToken)
    {
        if (Client(context.Settings.Environment) is not { } client || Uae is not { } uae)
            return Failed(AccountMissing);
        if (UaeFacts.Tin(EInvoiceSettingsDraft.HomeRegistration(context.Company)?.Number) is not { } tin)
            return Failed(TinMissing);
        try
        {
            if (await client.SignInAsync(cancellationToken) is { } refused)
                return refused.Passing ? Failed(Unreachable) : Failed(LoginRefused);

            var entity = await EntityAsync(client, uae, tin, cancellationToken);
            if (entity.Summary != null)
                return new EInvoiceConnectionResult { Ok = entity.Ok, Summary = entity.Summary, Environment = context.Settings.Environment };
            var found = entity.Found!;
            uae.EntityId = ACubeAnswer.Text(found["uuid"]) ?? ACubeAnswer.Text(found["id"]) ?? uae.EntityId;
            uae.EntityStatus = Status(ACubeAnswer.Text(found["status"]));
            uae.LegalNameEnglish = ACubeAnswer.Text(found["nameEn"]) ?? uae.LegalNameEnglish;
            uae.LegalNameArabic = ACubeAnswer.Text(found["nameAr"]) ?? uae.LegalNameArabic;
            var inactive = string.Equals(ACubeAnswer.Text(found["status"]), "Inactive", StringComparison.OrdinalIgnoreCase);
            return new EInvoiceConnectionResult
            {
                Ok = true,
                Environment = context.Settings.Environment,
                Summary = inactive ? Inactive : uae.EntityStatus switch
                {
                    UaeEntityStatus.Active => Active,
                    UaeEntityStatus.Pending => Pending,
                    _ => Reserved
                }
            };
        }
        catch (ACubeUnreachableException)
        {
            return Failed(Unreachable);
        }
    }

    /// <summary>The business as A-Cube holds it: the saved entity, the one with this TIN, or a new reservation of the TIN.</summary>
    private static async Task<(JsonObject? Found, bool Ok, string? Summary)> EntityAsync(ACubeClient client, UaeEInvoiceSettings uae, string tin, CancellationToken cancellationToken)
    {
        if (uae.EntityId is { Length: > 0 } saved)
        {
            var one = await client.GetAsync("/legal-entities/" + Uri.EscapeDataString(saved), cancellationToken);
            if (one.Ok && one.Json is JsonObject entity)
                return (entity, true, null);
            if (one.Status == HttpStatusCode.Forbidden)
                return (null, true, SubAccountOnly);
            if (one.Passing)
                throw new ACubeUnreachableException($"A-Cube answered {(int)one.Status} for legal entity {saved}.");
        }

        var list = await client.GetAsync("/legal-entities?tin=" + Uri.EscapeDataString(tin), cancellationToken);
        if (list.Status == HttpStatusCode.Forbidden)
            return (null, true, SubAccountOnly);
        if (list.Passing)
            throw new ACubeUnreachableException($"A-Cube answered {(int)list.Status} to the list of legal entities.");
        if (list.Ok && list.Items.FirstOrDefault(e => ACubeAnswer.Text(e["tin"]) == tin) is { } listed)
            return (listed, true, null);

        var reserved = await client.PostJsonAsync("/legal-entities", new JsonObject { ["tin"] = tin }, cancellationToken);
        if (reserved.Ok && reserved.Json is JsonObject created)
            return (created, true, null);
        return reserved.Status switch
        {
            HttpStatusCode.Forbidden => (null, true, SubAccountOnly),
            HttpStatusCode.Conflict => (null, false, TinTaken),
            HttpStatusCode.UnprocessableEntity or HttpStatusCode.BadRequest => (null, false, TinRefused),
            _ => throw new ACubeUnreachableException($"A-Cube answered {(int)reserved.Status} to reserving the TIN.")
        };
    }

    public async Task<EInvoiceRouteResult> SendAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        var track = record.Uae ??= new UaeTrack();
        // A document A-Cube already has is followed, never sent twice.
        if (track.ProviderId != null)
            return await PollAsync(submission, cancellationToken);
        if (Client(record.Environment) is not { } client)
            return Wait(WaitingForAccount, "No A-Cube sign-in.");
        try
        {
            var answer = await client.PostXmlAsync(Path(submission), submission.File.Content, cancellationToken);
            if (Passing(answer) is { } stop)
                return stop;
            if (answer.Ok && answer.Json is JsonObject created && ACubeAnswer.Text(created["uuid"]) is { } id)
                return Follow(created, id, record);

            // A-Cube may hold the document from a try whose answer was lost, so it is looked up by number before it counts as refused.
            var (earlier, lookupStop) = await SentEarlierAsync(client, submission, cancellationToken);
            if (lookupStop != null)
                return lookupStop;
            if (earlier != null && ACubeAnswer.Text(earlier["uuid"]) is { } earlierId)
                return Follow(earlier, earlierId, record);
            return answer.Status == HttpStatusCode.Conflict
                ? Rejected([Problem("409", Said(answer), Duplicate, DuplicateStep, EInvoiceProblemSource.TaxSystem)])
                : Rejected(Refusal(answer));
        }
        catch (ACubeUnreachableException ex)
        {
            return Retry(ex.Message);
        }
    }

    private EInvoiceRouteResult Follow(JsonObject document, string id, EInvoiceRecord record)
    {
        var track = record.Uae ??= new UaeTrack();
        track.ProviderId = id;
        if (ACubeAnswer.Text(document["recipientIdentifier"]) is { Length: > 0 } recipient)
            track.BuyerEndpoint = recipient;
        var outcome = Outcome(document, record, Now);
        return outcome.Status == EInvoiceStatus.Sending
            ? new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, CheckAgainAfter = TimeSpan.FromMinutes(2), HistoryText = SentToProvider, Ids = outcome.Ids }
            : outcome;
    }

    /// <summary>The business's outgoing document at A-Cube with this number, unless the buyer rejected it; a stop when A-Cube can't be asked.</summary>
    private async Task<(JsonObject? Found, EInvoiceRouteResult? Stop)> SentEarlierAsync(ACubeClient client, EInvoiceSubmission submission,
        CancellationToken cancellationToken)
    {
        var number = submission.Document.Number;
        if (string.IsNullOrEmpty(number))
            return (null, null);
        var field = UaeModule.IsCredit(submission.Document) ? "creditNoteNumber" : "invoiceNumber";
        var tin = UaeFacts.Tin(EInvoiceSettingsDraft.HomeRegistration(context.Company)?.Number);
        var list = await client.GetAsync($"{Path(submission)}?direction=outgoing&{field}={Uri.EscapeDataString(number)}"
            + (tin == null ? string.Empty : "&tin=" + tin), cancellationToken);
        if (Passing(list) is { } stop)
            return (null, stop);
        // A-Cube matches part of a number, so only the exact one counts.
        var found = list.Ok
            ? list.Items.FirstOrDefault(i => ACubeAnswer.Text(i[field]) == number
                && !string.Equals(ACubeAnswer.Text(i["status"]), "rejected", StringComparison.OrdinalIgnoreCase))
            : null;
        return (found, null);
    }

    public async Task<EInvoiceRouteResult> PollAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        if (record.Uae?.ProviderId is not { } id)
            return await SendAsync(submission, cancellationToken);
        if (Client(record.Environment) is not { } client)
            return Wait(WaitingForAccount, "No A-Cube sign-in.");
        try
        {
            var answer = await client.GetAsync(Path(submission) + "/" + Uri.EscapeDataString(id), cancellationToken);
            if (answer.Ok && answer.Json is JsonObject document)
                return Outcome(document, record, Now);
            return Passing(answer) ?? Retry($"A-Cube answered {(int)answer.Status} for document {id}.");
        }
        catch (ACubeUnreachableException ex)
        {
            return Retry(ex.Message);
        }
    }

    /// <summary>Keeps asking after delivery until the FTA has the report and the buyer has replied, or a month has passed.</summary>
    public async Task<EInvoiceRouteResult> FollowUpAsync(EInvoiceSubmission submission, string followUp, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        var done = new EInvoiceRouteResult { Status = record.Status };
        if (followUp != WatchFollowUp || record.Status is not (EInvoiceStatus.Accepted or EInvoiceStatus.AcceptedNotDelivered)
            || record.Uae?.ProviderId is not { } id || Client(record.Environment) is not { } client)
            return done;
        var watching = Now - (record.SentAt ?? record.IssuedAt ?? Now) < WatchFor;
        try
        {
            var answer = await client.GetAsync(Path(submission) + "/" + Uri.EscapeDataString(id), cancellationToken);
            if (!answer.Ok || answer.Json is not JsonObject document)
                return watching ? new EInvoiceRouteResult { Status = record.Status, CheckAgainAfter = ReportEvery } : done;
            var outcome = Outcome(document, record, Now);
            return new EInvoiceRouteResult
            {
                Status = outcome.Status, HistoryText = outcome.HistoryText, Problems = outcome.Problems, Ids = outcome.Ids,
                CheckAgainAfter = watching ? NextCheck(record.Uae!) : null
            };
        }
        catch (ACubeUnreachableException)
        {
            return watching ? new EInvoiceRouteResult { Status = record.Status, CheckAgainAfter = ReportEvery } : done;
        }
    }

    /// <summary>Supplier invoices and credit notes A-Cube received for the business since the last fetch, with their PINT AE files.</summary>
    public async Task<IReadOnlyList<IncomingEInvoice>> FetchIncomingAsync(DateTime since, CancellationToken cancellationToken)
    {
        if (Client(context.Settings.Environment) is not { } client
            || UaeFacts.Tin(EInvoiceSettingsDraft.HomeRegistration(context.Company)?.Number) is not { } tin)
            return [];
        var known = (context.Company.IncomingEInvoices ?? []).Where(i => i.Country == EInvoiceCountry.UnitedArabEmirates && i.SystemId != null)
            .Select(i => i.SystemId!).ToHashSet(StringComparer.Ordinal);
        var from = Uri.EscapeDataString(since.AddHours(-1).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
        var found = new List<IncomingEInvoice>();
        foreach (var kind in new[] { "invoices", "credit-notes" })
        {
            for (var page = 1; page <= IncomingPages; page++)
            {
                var list = await client.GetAsync($"/{kind}?direction=incoming&tin={tin}&status=received&createdAt%5Bgte%5D={from}&page={page}&itemsPerPage={IncomingPage}",
                    cancellationToken);
                // Throwing keeps the last fetch time, so nothing received meanwhile is skipped once A-Cube answers again.
                if (!list.Ok)
                    throw new ACubeUnreachableException($"A-Cube answered {(int)list.Status} to the list of received {kind}.");
                var items = list.Items;
                foreach (var item in items)
                {
                    if (ACubeAnswer.Text(item["uuid"]) is not { } id || !known.Add(id))
                        continue;
                    var source = await client.GetAsync($"/{kind}/{Uri.EscapeDataString(id)}/source", cancellationToken);
                    if (!source.Ok)
                        throw new ACubeUnreachableException($"A-Cube answered {(int)source.Status} for the file of received document {id}.");
                    found.Add(Incoming(item, id, source.Body));
                }
                if (items.Count < IncomingPage)
                    break;
            }
        }
        return found;
    }

    /// <summary>What A-Cube's statuses for a sent document mean for the record, with the track's three answers brought up to date.</summary>
    internal static EInvoiceRouteResult Outcome(JsonObject document, EInvoiceRecord record, DateTime now)
    {
        var track = record.Uae ??= new UaeTrack();
        var lines = new List<string>();
        var reportedOnly = UaeModule.IsReportedOnly(track.BuyerEndpoint);
        var status = ACubeAnswer.Text(document["status"])?.Trim().ToLowerInvariant() ?? string.Empty;

        switch (status)
        {
            case "delivered" when track.Delivery != UaeDelivery.Delivered:
                track.Delivery = UaeDelivery.Delivered;
                track.DeliveredAt ??= now;
                lines.Add(Delivered);
                break;
            case "accepted" when reportedOnly && track.Delivery != UaeDelivery.ReportedOnly:
                track.Delivery = UaeDelivery.ReportedOnly;
                lines.Add(ReportedOnly);
                break;
            case "accepted" when !reportedOnly:
                if (track.Delivery != UaeDelivery.Delivered)
                {
                    track.Delivery = UaeDelivery.Delivered;
                    track.DeliveredAt ??= now;
                    lines.Add(Delivered);
                }
                if (track.BuyerResponse != UaeBuyerResponse.Accepted)
                {
                    track.BuyerResponse = UaeBuyerResponse.Accepted;
                    track.RespondedAt ??= now;
                    lines.Add(BuyerAccepted);
                }
                break;
            case "delivery_failed" or "sending_failed" when track.Delivery != UaeDelivery.Failed:
                track.Delivery = UaeDelivery.Failed;
                lines.Add(DeliveryRetrying);
                break;
        }

        var reporting = ACubeAnswer.Text(document["reportingStatus"])?.Trim().ToLowerInvariant();
        var problems = new List<EInvoiceProblem>();
        var reported = reporting switch
        {
            "accepted" => UaeReporting.Accepted,
            "rejected" => UaeReporting.Rejected,
            "failed" => UaeReporting.Failed,
            _ => UaeReporting.Waiting
        };
        if (reported != track.Reporting)
        {
            track.Reporting = reported;
            if (reported != UaeReporting.Waiting)
                track.ReportedAt ??= now;
            lines.Add(reported switch { UaeReporting.Accepted => ReportAccepted, UaeReporting.Rejected => ReportRejected, _ => ReportFailed });
        }
        if (reported is UaeReporting.Rejected or UaeReporting.Failed)
            problems.Add(Problem("FTA-" + reporting!.ToUpperInvariant(), Reason(document), ReportRefusedMeaning, ReportRefusedStep, EInvoiceProblemSource.TaxSystem));

        var ids = new EInvoiceIdentifiers { ProviderName = UaeFacts.Provider(UaeProvider.ACube).Name };
        var history = lines.Count == 0 ? null : string.Join(". ", lines);
        if (status == "rejected")
        {
            track.BuyerResponse = UaeBuyerResponse.Rejected;
            track.RespondedAt ??= now;
            return new EInvoiceRouteResult
            {
                Status = EInvoiceStatus.RejectedByCustomer, HistoryText = BuyerRejected, Ids = ids,
                Problems = [Problem("MLS-RE", Reason(document), CustomerRefused, CustomerRefusedStep, EInvoiceProblemSource.Customer), .. problems]
            };
        }

        var arrived = track.Delivery is UaeDelivery.Delivered or UaeDelivery.ReportedOnly;
        if (!arrived)
            return new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, CheckAgainAfter = TimeSpan.FromMinutes(5), HistoryText = history ?? StillSending, Ids = ids };
        return new EInvoiceRouteResult
        {
            Status = EInvoiceStatus.Accepted, HistoryText = history, Ids = ids, Problems = problems,
            FollowUps = NextCheck(track) != null && record.Status is not (EInvoiceStatus.Accepted or EInvoiceStatus.AcceptedNotDelivered) ? [WatchFollowUp] : []
        };
    }

    /// <summary>How soon to ask again: often while the FTA result is out, now and then while the buyer may still reply, or never.</summary>
    internal static TimeSpan? NextCheck(UaeTrack track) =>
        track.Reporting == UaeReporting.Waiting ? ReportEvery
        : track.Delivery == UaeDelivery.Delivered && track.BuyerResponse == UaeBuyerResponse.None ? ReplyEvery
        : null;

    private static string Path(EInvoiceSubmission submission) =>
        UaeModule.IsCredit(submission.Document) ? "/credit-notes" : "/invoices";

    private static string? Reason(JsonObject document) =>
        new[] { "mlsReason", "reason", "rejectionReason", "reportingError", "errorMessage" }
            .Select(k => ACubeAnswer.Text(document[k])).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));

    private static string? Said(ACubeAnswer answer) => answer.Errors.Select(e => e.Text).FirstOrDefault();

    private static List<EInvoiceProblem> Refusal(ACubeAnswer answer)
    {
        var errors = answer.Errors;
        if (errors.Count == 0)
            return [Problem(((int)answer.Status).ToString(CultureInfo.InvariantCulture), null, FileRefused, FileRefusedStep, EInvoiceProblemSource.TaxSystem)];
        return errors.Select(e => Problem(e.Field ?? ((int)answer.Status).ToString(CultureInfo.InvariantCulture), e.Text, FileRefused, FileRefusedStep,
            EInvoiceProblemSource.TaxSystem)).ToList();
    }

    private static EInvoiceRouteResult? Passing(ACubeAnswer answer) =>
        answer.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden ? Wait(LoginRefused, $"A-Cube answered {(int)answer.Status}.")
        : answer.Passing ? Retry($"A-Cube answered {(int)answer.Status}.")
        : null;

    private static UaeEntityStatus Status(string? status) => status?.Trim().ToLowerInvariant() switch
    {
        "active" => UaeEntityStatus.Active,
        "pending" => UaeEntityStatus.Pending,
        "reserved" => UaeEntityStatus.Reserved,
        _ => UaeEntityStatus.Reserved
    };

    private static EInvoiceRouteResult Wait(string text, string error) =>
        new() { Status = EInvoiceStatus.WaitingToSend, TryAgain = true, HistoryText = text, Error = error };

    private static EInvoiceRouteResult Retry(string error) =>
        new() { Status = EInvoiceStatus.WaitingToSend, TryAgain = true, HistoryText = CouldNotReach, Error = error };

    private static EInvoiceRouteResult Rejected(List<EInvoiceProblem> problems) => new() { Status = EInvoiceStatus.Rejected, Problems = problems };

    private static EInvoiceConnectionResult Failed(string summary) => new() { Ok = false, Summary = summary };

    private static EInvoiceProblem Problem(string code, string? said, string meaning, string step, EInvoiceProblemSource source) => new()
    {
        Source = source, Code = code, SystemText = said, Meaning = meaning, WhatToDo = [step]
    };

    private IncomingEInvoice Incoming(JsonObject item, string id, byte[] file)
    {
        EInvoiceDocument? document;
        try
        {
            document = EInvoiceModules.TryRead(file, null);
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException or System.Xml.XmlException)
        {
            document = null;
        }
        return new IncomingEInvoice
        {
            Country = EInvoiceCountry.UnitedArabEmirates,
            Source = IncomingEInvoiceSource.TaxSystem,
            ReceivedAt = Now,
            SupplierName = document?.Seller.Name is { Length: > 0 } name ? name : ACubeAnswer.Text(item["senderName"]) ?? string.Empty,
            SupplierTaxId = document?.Seller.VatId ?? document?.Seller.TaxRegistrationId ?? ACubeAnswer.Text(item["senderIdentifier"]),
            Number = document?.Number ?? ACubeAnswer.Text(item["number"]) ?? ACubeAnswer.Text(item["documentNumber"]) ?? string.Empty,
            IssueDate = document?.IssueDate.ToDateTime(TimeOnly.MinValue) ?? Date(item["issueDate"]),
            DueDate = document?.DueDate?.ToDateTime(TimeOnly.MinValue),
            Total = document?.Totals.Payable ?? 0m,
            Currency = document?.Currency ?? UaeFacts.Currency,
            SystemId = id,
            Format = document?.Source?.Format ?? EInvoiceSourceFormat.Unknown,
            Profile = document?.Specification,
            FileName = $"acube-{id}.xml",
            File = file,
            Status = document == null ? IncomingEInvoiceStatus.NeedsALook : IncomingEInvoiceStatus.New
        };
    }

    private static DateTime? Date(JsonNode? node) =>
        DateTime.TryParse(ACubeAnswer.Text(node), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var date) ? date.Date : null;
}
