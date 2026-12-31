using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using static ArgoBooks.Core.EInvoicing.Greek.GreekMessages;

namespace ArgoBooks.Core.EInvoicing.Greek;

/// <summary>
/// Greece: invoices go as GOBL documents through the business's own Invopop workspace, whose IAPR workflow sends them to myDATA through ILYDA;
/// classifications, supplier invoices and rejections go to myDATA's ERP channel with the business's own user id and subscription key.
/// </summary>
public sealed partial class GreeceRoute(EInvoiceRouteContext context) : IEInvoiceRoute, IEInvoiceRejectsIncoming
{
    public const string IncomeClassification = "income-classification";

    /// <summary>The provider ILYDA names the step that sends invoices to myDATA.</summary>
    public const string SendStep = "ilyda.send";

    private static readonly TimeSpan FirstCheck = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan NextCheck = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan OriginalWait = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan GiveUpWaitingFor = TimeSpan.FromDays(2);

    private GreeceEInvoiceSettings Settings => (GreeceEInvoiceSettings)context.Settings;
    private DateTime Now => context.Clock.GetUtcNow().UtcDateTime;
    private InvopopClient? Invopop => string.IsNullOrWhiteSpace(context.Credentials.InvopopApiKey) ? null : new InvopopClient(context.Http, context.Credentials.InvopopApiKey);

    private MyDataClient? MyData => string.IsNullOrWhiteSpace(Settings.MyDataUserId) || string.IsNullOrWhiteSpace(context.Credentials.MyDataSubscriptionKey)
        ? null
        : new MyDataClient(context.Http, Settings.MyDataUserId.Trim(), context.Credentials.MyDataSubscriptionKey.Trim(), Settings.Environment);

    public async Task<EInvoiceConnectionResult> TestConnectionAsync(CancellationToken cancellationToken)
    {
        if (Invopop is not { } invopop)
            return new EInvoiceConnectionResult { Summary = ApiKeyMissing };
        bool sandbox;
        try
        {
            var workspace = await invopop.GetAsync("/access/v1/workspace", cancellationToken);
            if (workspace.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden || !workspace.Ok)
                return new EInvoiceConnectionResult { Summary = KeyRefused };
            sandbox = workspace.Body?["sandbox"]?.GetValue<bool>() ?? true;

            var workflows = await invopop.GetAsync("/transform/v1/workflows?schema=bill/invoice", cancellationToken);
            var workflow = workflows.Body?["list"]?.AsArray().FirstOrDefault(w => w?["disabled"]?.GetValue<bool>() != true && w?["draft"]?.GetValue<bool>() != true
                && w?["steps"]?.AsArray().Any(s => Text(s?["provider"]) == SendStep) == true);
            if (Text(workflow?["id"]) is not { } workflowId)
                return new EInvoiceConnectionResult { Summary = NoWorkflow };
            Settings.WorkflowId = workflowId;
        }
        catch (GreekTransportException)
        {
            return new EInvoiceConnectionResult { Summary = Unreachable };
        }

        var environment = sandbox ? EInvoiceEnvironment.Test : EInvoiceEnvironment.Production;
        var summary = sandbox ? ConnectedSandbox : ConnectedLive;
        Settings.Environment = environment;
        if (MyData != null)
        {
            try
            {
                var today = Now.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
                await MyData.GetAsync("RequestDocs", [("mark", "0"), ("dateFrom", today), ("dateTo", today)], cancellationToken);
            }
            catch (Exception ex) when (ex is MyDataAccessException or GreekTransportException)
            {
                summary = ConnectedMyDataRefused;
            }
        }
        return new EInvoiceConnectionResult { Ok = true, Environment = environment, Summary = summary };
    }

    public async Task<EInvoiceRouteResult> SendAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        if (Invopop is not { } invopop)
            return Rejection(Fixed("ARGO-GR-INVOPOP-KEY", ApiKeyMissing, ApiKeyStep));
        if (string.IsNullOrWhiteSpace(Settings.WorkflowId))
            return Rejection(Fixed("ARGO-GR-WORKFLOW", WorkflowMissing, WorkflowStep));
        var ids = submission.Record.Ids;
        var entryId = ids.InvopopId ??= Guid.CreateVersion7(context.Clock.GetUtcNow()).ToString();
        var jobId = ids.InvopopJobId ??= Guid.CreateVersion7(context.Clock.GetUtcNow()).ToString();

        var entry = await invopop.PutAsync("/silo/v1/entries/" + entryId,
            new JsonObject { ["data"] = JsonNode.Parse(submission.File.Content) }, cancellationToken);
        if (!entry.Ok && entry.Status != HttpStatusCode.Conflict)
            return Answered(entry);

        var job = await StartJobAsync(invopop, entryId, jobId, cancellationToken);
        if (!job.Ok && job.Status != HttpStatusCode.Conflict)
            return Answered(job);
        if (job.Ok && Text(job.Body?["completed_at"]) != null)
            return Finished(submission, job.Body!);
        return new EInvoiceRouteResult
        {
            Status = EInvoiceStatus.Sending, CheckAgainAfter = FirstCheck, HistoryText = SentToInvopop,
            Ids = new EInvoiceIdentifiers { InvopopId = entryId, InvopopJobId = jobId }
        };
    }

    public async Task<EInvoiceRouteResult> PollAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        if (Invopop is not { } invopop)
            return Rejection(Fixed("ARGO-GR-INVOPOP-KEY", ApiKeyMissing, ApiKeyStep));
        if (submission.Record.Ids.InvopopJobId is not { } jobId)
            return await SendAsync(submission, cancellationToken);
        var job = await invopop.GetAsync("/transform/v1/jobs/" + jobId, cancellationToken);
        if (job.Status == HttpStatusCode.NotFound)
            return EInvoiceRouteResult.Retry("Invopop has no job " + jobId);
        if (!job.Ok)
            return Answered(job);
        if (Text(job.Body?["completed_at"]) == null)
            return new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, CheckAgainAfter = NextCheck, HistoryText = SentToInvopop };

        var result = Finished(submission, job.Body!);
        if (!result.TryAgain)
            return result;

        // A credit note sent before myDATA has finished recording its original is sent again in a new job a while later.
        if (submission.Record.SentAt is { } sent && Now - sent > GiveUpWaitingFor)
            return Rejection(Fixed("301", NotFound, NotFoundStep));
        var next = Guid.CreateVersion7(context.Clock.GetUtcNow()).ToString();
        var again = await StartJobAsync(invopop, submission.Record.Ids.InvopopId!, next, cancellationToken);
        if (!again.Ok && again.Status != HttpStatusCode.Conflict)
            return Answered(again);
        return new EInvoiceRouteResult
        {
            Status = EInvoiceStatus.Sending, CheckAgainAfter = OriginalWait, HistoryText = OriginalNotReady,
            Ids = new EInvoiceIdentifiers { InvopopJobId = next }
        };
    }

    public async Task<EInvoiceRouteResult> FollowUpAsync(EInvoiceSubmission submission, string followUp, CancellationToken cancellationToken)
    {
        if (followUp != IncomeClassification || submission.Record.Ids.Mark is not { } mark || MyData is not { } myData)
            return new EInvoiceRouteResult { Status = submission.Record.Status };
        var greek = GreekInvoice.From(context.Company, submission.Document);
        var answer = MyDataReader.Responses(await myData.PostAsync("SendIncomeClassification", MyDataWriter.IncomeClassifications(mark, greek), null, cancellationToken));
        if (answer.Any(r => r.StatusCode == "TechnicalError"))
            return EInvoiceRouteResult.Retry(Describe(answer));
        return new EInvoiceRouteResult
        {
            Status = submission.Record.Status,
            HistoryText = answer.Count > 0 && answer.All(r => r.Ok) ? IncomeClassified : IncomeRefused,
            Error = answer.All(r => r.Ok) ? null : Describe(answer)
        };
    }

    public async Task<IReadOnlyList<IncomingEInvoice>> FetchIncomingAsync(DateTime since, CancellationToken cancellationToken)
    {
        if (MyData is not { } myData)
            return [];
        foreach (var item in (context.Company.IncomingEInvoices ?? []).Where(i => i.ClassificationPending && i.Country == EInvoiceCountry.Greece).ToList())
            await ClassifyExpenseAsync(item, cancellationToken);

        var found = new List<IncomingEInvoice>();
        var mark = Settings.LastIncomingMark ?? "0";
        var query = new List<(string, string)> { ("mark", mark) };
        if (Settings.LastIncomingMark == null)
            query.AddRange([("dateFrom", since.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)), ("dateTo", Now.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture))]);
        var highest = long.TryParse(mark, out var m) ? m : 0;
        for (var page = 0; page < 20; page++)
        {
            var (invoices, next) = MyDataReader.Requested(await myData.GetAsync("RequestDocs", query, cancellationToken));
            foreach (var (systemId, file) in invoices)
            {
                if (long.TryParse(systemId, out var value))
                    highest = Math.Max(highest, value);
                EInvoiceDocument document;
                try
                {
                    document = new MyDataReader().Read(file);
                }
                catch (FormatException)
                {
                    continue;
                }
                found.Add(new IncomingEInvoice
                {
                    Country = EInvoiceCountry.Greece, Source = IncomingEInvoiceSource.TaxSystem, ReceivedAt = Now,
                    SupplierName = document.Seller.Name, SupplierTaxId = document.Seller.VatId, Number = document.Number,
                    IssueDate = document.IssueDate == default ? null : document.IssueDate.ToDateTime(TimeOnly.MinValue),
                    Total = IncomingEInvoices.Payable(document), Currency = document.Currency, SystemId = systemId, Format = EInvoiceSourceFormat.MyData,
                    Profile = document.Country.Greece?.InvoiceType, FileName = (systemId ?? document.Number) + ".xml", File = file
                });
            }
            if (next is not { } token)
                break;
            query.RemoveAll(q => q.Item1 is "nextPartitionKey" or "nextRowKey");
            query.AddRange([("nextPartitionKey", token.PartitionKey), ("nextRowKey", token.RowKey)]);
        }
        if (highest > 0)
            Settings.LastIncomingMark = highest.ToString(CultureInfo.InvariantCulture);
        return found;
    }

    public async Task<EInvoiceConnectionResult> RejectIncomingAsync(IncomingEInvoice item, string reason, CancellationToken cancellationToken)
    {
        if (MyData is not { } myData)
            return new EInvoiceConnectionResult { Summary = MyDataKeysMissing };
        if (string.IsNullOrWhiteSpace(item.SystemId))
            return new EInvoiceConnectionResult { Summary = NoMark };
        try
        {
            var answer = MyDataReader.Responses(await myData.PostAsync("SendExpensesClassification", MyDataWriter.Reject(item.SystemId), null, cancellationToken));
            return answer.Count > 0 && answer.All(r => r.Ok)
                ? new EInvoiceConnectionResult { Ok = true, Summary = Rejected }
                : new EInvoiceConnectionResult { Summary = Refused };
        }
        catch (MyDataAccessException)
        {
            return new EInvoiceConnectionResult { Summary = MyDataKeysRefused };
        }
        catch (GreekTransportException)
        {
            return new EInvoiceConnectionResult { Summary = MyDataUnreachable };
        }
    }

    /// <summary>Sends a supplier invoice's expense classification with the default category and type; on success it is no longer pending.</summary>
    public async Task<EInvoiceConnectionResult> ClassifyExpenseAsync(IncomingEInvoice item, CancellationToken cancellationToken)
    {
        if (MyData is not { } myData)
            return new EInvoiceConnectionResult { Summary = MyDataKeysMissing };
        if (string.IsNullOrWhiteSpace(item.SystemId))
            return new EInvoiceConnectionResult { Summary = NoMark };

        var perInvoice = false;
        string receivedType = "1.1";
        List<MyDataRow> rows;
        if (MyDataReader.Rows(item.File) is { } read)
            (receivedType, rows) = read;
        else
        {
            perInvoice = true;
            rows = (IncomingEInvoices.Read(item)?.VatBreakdown ?? []).Select(b => new MyDataRow(1, b.TaxableAmount, b.TaxAmount,
                b.Rate > 0 ? GreekCodes.VatCategoryFor(b.Rate) : 7, b.Rate > 0 ? null : GreekCodes.ExemptionFor(b.Category))).ToList();
        }
        if (rows.Count == 0)
            return new EInvoiceConnectionResult { Summary = ExpenseRefused };
        var category = string.IsNullOrWhiteSpace(Settings.ExpenseCategory) ? "category2_1" : Settings.ExpenseCategory;
        var type = GreekCodes.ExpenseType(receivedType, category, Settings.ExpenseType);
        try
        {
            var answer = MyDataReader.Responses(await myData.PostAsync("SendExpensesClassification",
                MyDataWriter.ExpensesClassifications(item.SystemId, rows, category, type), perInvoice ? "postPerInvoice=true" : null, cancellationToken));
            if (answer.Count == 0 || !answer.All(r => r.Ok))
                return new EInvoiceConnectionResult { Summary = ExpenseRefused };
            item.ClassificationPending = false;
            item.ClassificationMark = answer[0].ClassificationMark;
            context.Company.MarkAsModified();
            return new EInvoiceConnectionResult { Ok = true, Summary = ExpenseClassified };
        }
        catch (MyDataAccessException)
        {
            return new EInvoiceConnectionResult { Summary = MyDataKeysRefused };
        }
        catch (GreekTransportException)
        {
            return new EInvoiceConnectionResult { Summary = MyDataUnreachable };
        }
    }

    private Task<InvopopAnswer> StartJobAsync(InvopopClient invopop, string entryId, string jobId, CancellationToken cancellationToken) =>
        invopop.PutAsync("/transform/v1/jobs/" + jobId, new JsonObject { ["workflow_id"] = Settings.WorkflowId, ["silo_entry_id"] = entryId }, cancellationToken);

    /// <summary>Reads a finished job: the faults it ran into, or the MARK, UID, authentication code, QR address and provider stamped on the envelope.</summary>
    private EInvoiceRouteResult Finished(EInvoiceSubmission submission, JsonNode job)
    {
        // Invopop's job status can say OK when its rescue steps ran, so the faults decide.
        var faults = job["faults"]?.AsArray().Where(f => f != null).Select(f => (Provider: Text(f!["provider"]), Code: Text(f["code"]), Message: Text(f["message"]))).ToList() ?? [];
        if (faults.Count > 0)
        {
            if (faults.Select(f => DuplicateMark().Match(f.Message ?? string.Empty)).FirstOrDefault(m => m.Success) is { } duplicate)
                return Accepted(new EInvoiceIdentifiers { Mark = duplicate.Groups[1].Value }, job);
            if (faults.Any(f => f.Code == "301" || (f.Message ?? string.Empty).Contains("error 301", StringComparison.OrdinalIgnoreCase)))
                return EInvoiceRouteResult.Retry(string.Join("; ", faults.Select(f => f.Message)));
            return Rejection([.. faults.Select(f => Problem(MyDataCode(f.Code, f.Message) ?? f.Provider, f.Message))]);
        }

        var stamps = job["envelope"]?["head"]?["stamps"]?.AsArray().Where(s => s != null)
            .ToDictionary(s => Text(s!["prv"]) ?? string.Empty, s => Text(s!["val"])) ?? [];
        if (stamps.GetValueOrDefault("iapr-mark") is not { } mark)
        {
            var errors = job["intents"]?.AsArray().SelectMany(i => i?["events"]?.AsArray() ?? [])
                .Where(e => Text(e?["status"]) is "ERR" or "KO").Select(e => Problem(Text(e!["code"]), Text(e["message"]))).ToList() ?? [];
            return Rejection(errors.Count > 0 ? errors : [Fixed("ARGO-GR-NO-MARK", Unfinished, UnfinishedStep)]);
        }
        return Accepted(new EInvoiceIdentifiers
        {
            Mark = mark, Uid = stamps.GetValueOrDefault("iapr-uid"), AuthenticationCode = stamps.GetValueOrDefault("iapr-hash"),
            QrUrl = stamps.GetValueOrDefault("iapr-qr"), ProviderName = stamps.GetValueOrDefault("iapr-provider")
        }, job);
    }

    private EInvoiceRouteResult Accepted(EInvoiceIdentifiers ids, JsonNode job) => new()
    {
        Status = EInvoiceStatus.Accepted,
        HistoryText = MarkReceived,
        Ids = ids,
        Receipts = job["envelope"] is { } envelope
            ? [new EInvoiceReceipt { At = Now, Kind = "GOBL", FileName = "envelope.json", Content = Encoding.UTF8.GetBytes(envelope.ToJsonString()) }]
            : [],
        FollowUps = MyData != null ? [IncomeClassification] : []
    };

    private static EInvoiceRouteResult Answered(InvopopAnswer answer)
    {
        if (answer.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return Rejection(Fixed("ARGO-GR-INVOPOP-KEY", KeyRefused, KeyRefusedStep));
        if (answer.Status == HttpStatusCode.NotFound)
            return Rejection(Fixed("ARGO-GR-WORKFLOW", WorkflowMissing, WorkflowStep));
        var (key, message) = answer.Error;
        var fields = answer.Body?["fields"] is { } detail ? " " + detail.ToJsonString() : string.Empty;
        return Rejection(Problem(answer.Status is HttpStatusCode.UnprocessableEntity or HttpStatusCode.BadRequest ? "validation" : key, message + fields));
    }

    private static EInvoiceRouteResult Rejection(params IEnumerable<EInvoiceProblem> problems) =>
        new() { Status = EInvoiceStatus.Rejected, HistoryText = EInvoiceResults.RejectedText, Problems = [.. problems] };

    // ILYDA passes myDATA's numbered errors through in the fault, such as "Fatal error 301: ...".
    private static string? MyDataCode(string? code, string? message) =>
        code is { Length: > 0 } && code.All(char.IsAsciiDigit) ? code : ErrorNumber().Match(message ?? string.Empty) is { Success: true } m ? m.Groups[1].Value : null;

    private static string Describe(IEnumerable<MyDataResponse> answer) =>
        string.Join("; ", answer.Select(r => r.StatusCode + " " + string.Join(", ", r.Errors.Select(e => e.Code + " " + e.Message))));

    [GeneratedRegex(@"MARK:\s*(\d{6,})")]
    private static partial Regex DuplicateMark();

    [GeneratedRegex(@"error\s+(\d{3})", RegexOptions.IgnoreCase)]
    private static partial Regex ErrorNumber();
}
