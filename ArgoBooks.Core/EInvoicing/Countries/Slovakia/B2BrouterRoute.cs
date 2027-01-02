using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using static ArgoBooks.Core.EInvoicing.Slovak.B2BrouterMessages;

namespace ArgoBooks.Core.EInvoicing.Slovak;

/// <summary>Sends Slovak e-invoices through the business's own B2Brouter account, follows each one until it can't change, and fetches what suppliers send.</summary>
public sealed class B2BrouterRoute(EInvoiceRouteContext context) : IEInvoiceRoute, IEInvoiceRejectsIncoming
{
    /// <summary>The follow-up that watches a delivered invoice until the customer can no longer refuse it.</summary>
    public const string WatchFollowUp = "b2brouter-watch";

    public const string CouldNotReach = "Couldn't reach B2Brouter, trying again soon";

    private static readonly TimeSpan WatchFor = TimeSpan.FromDays(30);
    private static readonly TimeSpan WatchEvery = TimeSpan.FromHours(6);
    private const int IncomingPage = 100;
    private const int IncomingPages = 10;

    private string? Key => context.Credentials.B2BrouterApiKey?.Trim() is { Length: > 0 } key ? key : null;
    private SlovakiaEInvoiceSettings? Slovakia => context.Settings as SlovakiaEInvoiceSettings;
    private DateTime Now => context.Clock.GetUtcNow().UtcDateTime;

    public async Task<EInvoiceConnectionResult> TestConnectionAsync(CancellationToken cancellationToken)
    {
        if (Key is not { } key)
            return Failed(KeyMissing);
        if (context.Settings.Environment == EInvoiceEnvironment.Production && B2BrouterClient.IsTestKey(key))
            return Failed(SandboxKeyForLive);
        try
        {
            var (account, problem) = await AccountAsync(new B2BrouterClient(context.Http, key), cancellationToken);
            if (account == null)
                return Failed(problem ?? NoCompany);
            if (Text(account["country"]) is { Length: > 0 } country && !country.Equals("sk", StringComparison.OrdinalIgnoreCase))
                return Failed(NotSlovak);
            var sandbox = B2BrouterClient.IsTestKey(key);
            return new EInvoiceConnectionResult
            {
                Ok = true,
                Environment = sandbox ? EInvoiceEnvironment.Test : EInvoiceEnvironment.Production,
                Summary = sandbox ? ConnectedSandbox : ConnectedLive,
                PlanName = Plan(account)
            };
        }
        catch (B2BrouterUnreachableException)
        {
            return Failed(Unreachable);
        }
    }

    public async Task<EInvoiceRouteResult> SendAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        if (Usable(record) is { } waiting)
            return waiting;
        var client = new B2BrouterClient(context.Http, Key!);
        try
        {
            if (record.Ids.B2BrouterId is { } earlier)
            {
                var known = await client.GetAsync("/invoices/" + earlier, cancellationToken);
                if (known.Ok && Invoice(known) is { } invoice)
                {
                    // An invoice B2Brouter already has on its way is followed, never sent twice.
                    if (State(invoice) is not ("new" or "draft" or "error"))
                        return Outcome(invoice, record);
                    await client.DeleteAsync("/invoices/" + earlier, cancellationToken);
                }
                else if (Passing(known) is { } stop)
                    return stop;
                record.Ids.B2BrouterId = null;
            }

            var (account, problem) = await AccountAsync(client, cancellationToken);
            if (account == null || Text(account["id"]) is not { } accountId)
                return Wait(problem ?? NoCompany, "No B2Brouter account for this key.");

            var imported = await client.UploadAsync($"/accounts/{Uri.EscapeDataString(accountId)}/invoices/import?send_after_import=false&issued=true",
                submission.File.Content, cancellationToken);
            if (Passing(imported) is { } notImported)
                return notImported;
            if (!imported.Ok || Invoice(imported) is not { } created || Text(created["id"]) is not { } id)
                return Rejected(Refusal(imported), null);

            // The id is kept at once, so an outage before the send can't make the next try import the invoice twice.
            record.Ids.B2BrouterId = id;
            if (InvoiceErrors(created) is { Count: > 0 } errors)
                return Rejected(errors.Select(e => Problem(null, e, FileRefused, FileRefusedStep)).ToList(), id);

            var sent = await client.PostAsync("/invoices/send_invoice/" + id, null, cancellationToken);
            if (Passing(sent) is { } notSent)
                return notSent;
            if (!sent.Ok)
                return Rejected(Refusal(sent), id);
            return new EInvoiceRouteResult
            {
                Status = EInvoiceStatus.Sending, CheckAgainAfter = TimeSpan.FromMinutes(2), HistoryText = SentToB2Brouter,
                Ids = new EInvoiceIdentifiers { B2BrouterId = id }
            };
        }
        catch (B2BrouterUnreachableException ex)
        {
            return Retry(ex.Message);
        }
    }

    public async Task<EInvoiceRouteResult> PollAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        if (record.Ids.B2BrouterId is not { } id)
            return await SendAsync(submission, cancellationToken);
        if (Usable(record) is { } waiting)
            return waiting;
        try
        {
            var answer = await new B2BrouterClient(context.Http, Key!).GetAsync("/invoices/" + id, cancellationToken);
            if (answer.Ok && Invoice(answer) is { } invoice)
                return Outcome(invoice, record);
            if (answer.Status == HttpStatusCode.NotFound)
                return Rejected([Problem("resource_missing", null, Missing, MissingStep)], id);
            return Passing(answer) ?? Retry($"B2Brouter answered {(int)answer.Status} for invoice {id}.");
        }
        catch (B2BrouterUnreachableException ex)
        {
            return Retry(ex.Message);
        }
    }

    /// <summary>Watches a delivered invoice: the customer's refusal ends it as rejected, and the Financial Administration's answer is noted once.</summary>
    public async Task<EInvoiceRouteResult> FollowUpAsync(EInvoiceSubmission submission, string followUp, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        var done = new EInvoiceRouteResult { Status = record.Status };
        if (followUp != WatchFollowUp || record.Status != EInvoiceStatus.Accepted || record.Ids.B2BrouterId is not { } id || Key is not { } key)
            return done;
        var watching = Now - (record.SentAt ?? record.IssuedAt ?? Now) < WatchFor;
        var again = new EInvoiceRouteResult { Status = record.Status, CheckAgainAfter = WatchEvery };
        try
        {
            var client = new B2BrouterClient(context.Http, key);
            var answer = await client.GetAsync("/invoices/" + id, cancellationToken);
            if (!answer.Ok || Invoice(answer) is not { } invoice)
                return watching ? again : done;
            var state = State(invoice);
            if (state == "refused")
                return Refused(invoice);

            string? line = null;
            var reported = record.History.Any(h => h.Text is TaxDataReported or TaxDataRefused);
            if (!reported && TaxReportId(invoice) is { } report)
            {
                var tdd = await client.GetAsync("/tax_reports/" + report, cancellationToken);
                line = (tdd.Ok ? Text(tdd.Json?["tax_report"]?["state"]) : null) switch
                {
                    "registered" => TaxDataReported,
                    "refused" => TaxDataRefused,
                    "error" => TaxDataNotReported,
                    _ => null
                };
                reported = line is TaxDataReported or TaxDataRefused;
                if (line != null && record.History.Any(h => h.Text == line))
                    line = null;
            }

            var refusable = state is "sent" or "registered" or "read" or "downloaded" or "annotated";
            var keep = watching && (refusable || (!reported && TaxReportId(invoice) != null));
            return new EInvoiceRouteResult { Status = record.Status, HistoryText = line, CheckAgainAfter = keep ? WatchEvery : null };
        }
        catch (B2BrouterUnreachableException)
        {
            return watching ? again : done;
        }
    }

    public async Task<IReadOnlyList<IncomingEInvoice>> FetchIncomingAsync(DateTime since, CancellationToken cancellationToken)
    {
        if (Key is not { } key || B2BrouterClient.IsTestKey(key) != (context.Settings.Environment == EInvoiceEnvironment.Test))
            return [];
        var client = new B2BrouterClient(context.Http, key);
        var (account, problem) = await AccountAsync(client, cancellationToken);
        // Throwing keeps the last fetch time, so nothing received meanwhile is skipped once the key works again.
        if (account == null || Text(account["id"]) is not { } accountId)
            throw new B2BrouterUnreachableException(problem ?? NoCompany);

        var from = since.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var known = (context.Company.IncomingEInvoices ?? []).Where(i => i.Country == EInvoiceCountry.Slovakia && i.SystemId != null)
            .Select(i => i.SystemId!).ToHashSet(StringComparer.Ordinal);
        var found = new List<IncomingEInvoice>();
        for (var page = 0; page < IncomingPages; page++)
        {
            var list = await client.GetAsync($"/accounts/{Uri.EscapeDataString(accountId)}/invoices?type=ReceivedInvoice&updated_at_from={from}" +
                                             $"&offset={page * IncomingPage}&limit={IncomingPage}", cancellationToken);
            if (!list.Ok)
                throw new B2BrouterUnreachableException($"B2Brouter answered {(int)list.Status} to the list of received invoices.");
            var items = (list.Json?["invoices"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
            foreach (var item in items)
            {
                if (Text(item["id"]) is not { } id || !known.Add(id))
                    continue;
                var original = await client.GetAsync($"/invoices/{id}/as/original", cancellationToken);
                if (!original.Ok)
                    throw new B2BrouterUnreachableException($"B2Brouter answered {(int)original.Status} for the file of received invoice {id}.");
                found.Add(Incoming(item, id, original.Body));
            }
            if (items.Count < IncomingPage)
                break;
        }
        return found;
    }

    /// <summary>Tells the supplier, through B2Brouter, that the business refuses their invoice.</summary>
    public async Task<EInvoiceConnectionResult> RejectIncomingAsync(IncomingEInvoice item, string reason, CancellationToken cancellationToken)
    {
        if (Key is not { } key)
            return Failed(KeyMissing);
        if (item.SystemId is not { } id)
            return Failed(RejectNotPossible);
        try
        {
            var answer = await new B2BrouterClient(context.Http, key).PostAsync($"/invoices/{Uri.EscapeDataString(id)}/mark_as",
                new JsonObject { ["state"] = "refused", ["reason"] = reason }, cancellationToken);
            if (answer.Ok)
                return new EInvoiceConnectionResult { Ok = true, Summary = RejectSent };
            return Failed(B2BrouterMessages.IsKeyProblem(answer) ? KeyText(answer) : RejectNotPossible);
        }
        catch (B2BrouterUnreachableException)
        {
            return Failed(Unreachable);
        }
    }

    /// <summary>What a state of an issued invoice means for the record.</summary>
    internal static EInvoiceRouteResult Outcome(JsonObject invoice, EInvoiceRecord record)
    {
        var ids = new EInvoiceIdentifiers { B2BrouterId = Text(invoice["id"]) ?? record.Ids.B2BrouterId };
        return State(invoice) switch
        {
            "new" or "draft" or "sending" => new EInvoiceRouteResult
                { Status = EInvoiceStatus.Sending, CheckAgainAfter = TimeSpan.FromMinutes(5), HistoryText = StillSending, Ids = ids },
            "sent" or "registered" or "read" or "downloaded" or "annotated" or "accepted" or "allegedly_paid" or "paid" or "closed"
                => new EInvoiceRouteResult { Status = EInvoiceStatus.Accepted, HistoryText = Delivered, Ids = ids, FollowUps = [WatchFollowUp] },
            "refused" => Refused(invoice),
            "error" when NoReceiver(invoice) => new EInvoiceRouteResult { Status = EInvoiceStatus.AcceptedNotDelivered, HistoryText = NotOnPeppol, Ids = ids },
            "error" => new EInvoiceRouteResult
            {
                Status = EInvoiceStatus.Rejected, Ids = ids,
                Problems = DeliveryErrors(invoice) is { Count: > 0 } errors
                    ? errors.Select(Delivery).ToList()
                    : [Problem(null, null, DeliveryFailed, DeliveryFailedStep)]
            },
            _ => new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, CheckAgainAfter = WatchEvery, HistoryText = StillSending, Ids = ids }
        };
    }

    private static EInvoiceRouteResult Refused(JsonObject invoice)
    {
        var reasons = (invoice["state_reasons"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        var code = reasons.Select(r => Text(r["code"])).FirstOrDefault(c => !string.IsNullOrWhiteSpace(c)) ?? Text(invoice["refuse_reason_code"]);
        var texts = reasons.Select(r => Text(r["text"])).Where(t => !string.IsNullOrWhiteSpace(t)).ToList();
        var said = Text(invoice["refuse_reason"]) is { Length: > 0 } reason ? reason : texts.Count > 0 ? string.Join("; ", texts) : null;
        return new EInvoiceRouteResult
        {
            Status = EInvoiceStatus.RejectedByCustomer, HistoryText = RefusedByCustomer,
            Ids = new EInvoiceIdentifiers { B2BrouterId = Text(invoice["id"]) },
            Problems = [Problem(code ?? "REFUSED", said, CustomerRefused, CustomerRefusedStep, EInvoiceProblemSource.Customer)]
        };
    }

    // B2Brouter marks a buyer that isn't on Peppol with PEPPOL_NO_RECEIVER, which can sit in the code, the message or the reasons.
    private static bool NoReceiver(JsonObject invoice) =>
        new[] { Text(invoice["error_code"]), Text(invoice["error_message"]) }
            .Concat(DeliveryErrors(invoice))
            .Concat(((invoice["state_reasons"] as JsonArray)?.OfType<JsonObject>() ?? []).Select(r => Text(r["code"])))
            .Any(t => t != null && t.Contains("NO_RECEIVER", StringComparison.OrdinalIgnoreCase));

    private static List<string> DeliveryErrors(JsonObject invoice)
    {
        var errors = InvoiceErrors(invoice);
        if (errors.Count == 0 && Text(invoice["error_message"]) is { Length: > 0 } message)
            errors.Add(message);
        return errors;
    }

    private static List<string> InvoiceErrors(JsonObject invoice) =>
        ((invoice["errors"] as JsonArray) ?? []).Select(e => e is JsonObject o ? Text(o["error"]) : Text(e)).OfType<string>()
            .Where(t => t.Trim().Length > 0).ToList();

    private static string? TaxReportId(JsonObject invoice) => (invoice["tax_report_ids"] as JsonArray)?.Select(Text).LastOrDefault(t => t != null);

    private static JsonObject? Invoice(B2BrouterAnswer answer) => answer.Json?["invoice"] as JsonObject;

    private static string State(JsonObject invoice) => Text(invoice["state"])?.Trim().ToLowerInvariant() ?? string.Empty;

    private static string? Text(JsonNode? node) => B2BrouterAnswer.Text(node);

    /// <summary>The company in B2Brouter this key sends for: the saved account, or the one with this company's IČ DPH or IČO, or the only one.</summary>
    private async Task<(JsonObject? Account, string? Problem)> AccountAsync(B2BrouterClient client, CancellationToken cancellationToken)
    {
        if (Slovakia?.AccountId is { Length: > 0 } saved)
        {
            var one = await client.GetAsync("/accounts/" + Uri.EscapeDataString(saved), cancellationToken);
            if (one.Ok && one.Json?["account"] is JsonObject account)
                return (account, null);
            if (B2BrouterMessages.IsPassing(one))
                throw new B2BrouterUnreachableException($"B2Brouter answered {(int)one.Status} for account {saved}.");
        }

        var list = await client.GetAsync("/accounts?limit=500", cancellationToken);
        if (B2BrouterMessages.IsKeyProblem(list))
            return (null, KeyText(list));
        if (!list.Ok)
            throw new B2BrouterUnreachableException($"B2Brouter answered {(int)list.Status} to the list of accounts.");
        var accounts = (list.Json?["accounts"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        var vat = CompanyIcDph();
        var ico = Digits(context.Company.Settings.Company.EInvoicing?.LegalRegistrationId);
        var chosen = accounts.FirstOrDefault(a => vat != null && SlovakIds.IcDph(Text(a["tin_value"])) == vat)
                     ?? accounts.FirstOrDefault(a => ico.Length > 0 && Digits(Text(a["cin_value"])) == ico)
                     ?? (accounts.Count == 1 ? accounts[0] : null);
        if (chosen == null)
            return (null, accounts.Count == 0 ? NoCompany : SeveralCompanies);
        if (Slovakia != null)
            Slovakia.AccountId = Text(chosen["id"]);
        return (chosen, null);
    }

    private string? CompanyIcDph() =>
        EInvoiceSettingsDraft.HomeRegistration(context.Company)?.Number is { } number ? SlovakIds.IcDph(number) ?? SlovakIds.IcDph("SK" + number) : null;

    /// <summary>The result that holds a document back until the key works and matches the system it was issued for, or null when it can go.</summary>
    private EInvoiceRouteResult? Usable(EInvoiceRecord record)
    {
        if (Key is not { } key)
            return Wait(WaitingForKey, "No B2Brouter API key.");
        // A sandbox invoice must never reach a real customer, and a real one must not end in the sandbox.
        if (B2BrouterClient.IsTestKey(key) != (record.Environment == EInvoiceEnvironment.Test))
            return Wait(KeyDoesNotMatch, "The B2Brouter key is for another system than the invoice.");
        return null;
    }

    private static EInvoiceRouteResult? Passing(B2BrouterAnswer answer) =>
        B2BrouterMessages.IsKeyProblem(answer) ? Wait(KeyText(answer), $"B2Brouter answered {(int)answer.Status}.")
        : B2BrouterMessages.IsPassing(answer) ? Retry($"B2Brouter answered {(int)answer.Status}.")
        : null;

    private static EInvoiceRouteResult Wait(string text, string error) =>
        new() { Status = EInvoiceStatus.WaitingToSend, TryAgain = true, HistoryText = text, Error = error };

    private static EInvoiceRouteResult Retry(string error) =>
        new() { Status = EInvoiceStatus.WaitingToSend, TryAgain = true, HistoryText = CouldNotReach, Error = error };

    private static EInvoiceRouteResult Rejected(List<EInvoiceProblem> problems, string? id) => new()
    {
        Status = EInvoiceStatus.Rejected, Problems = problems, Ids = id == null ? null : new EInvoiceIdentifiers { B2BrouterId = id }
    };

    private static EInvoiceConnectionResult Failed(string summary) => new() { Ok = false, Summary = summary };

    private static string? Plan(JsonObject account) =>
        account["transactions_limit"] is JsonValue limit && limit.TryGetValue<int>(out var most) && most > 0
            ? string.Format(CultureInfo.InvariantCulture, PlanFormat, account["transactions_count"] is JsonValue used && used.TryGetValue<int>(out var count) ? count : 0, most)
            : null;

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
        var contact = item["contact"] as JsonObject;
        return new IncomingEInvoice
        {
            Country = EInvoiceCountry.Slovakia,
            Source = IncomingEInvoiceSource.TaxSystem,
            ReceivedAt = Now,
            SupplierName = document?.Seller.Name is { Length: > 0 } name ? name : Text(contact?["name"]) ?? string.Empty,
            SupplierTaxId = document?.Seller.VatId ?? Text(contact?["tin_value"]) ?? document?.Seller.TaxRegistrationId,
            Number = document?.Number ?? Text(item["number"]) ?? string.Empty,
            IssueDate = document?.IssueDate.ToDateTime(TimeOnly.MinValue) ?? Date(item["date"]),
            DueDate = document?.DueDate?.ToDateTime(TimeOnly.MinValue) ?? Date(item["due_date"]),
            Total = document?.Totals.Payable ?? (item["total"] is JsonValue total && total.TryGetValue<decimal>(out var amount) ? amount : 0m),
            Currency = document?.Currency ?? Text(item["currency"]) ?? "EUR",
            SystemId = id,
            Format = document?.Source?.Format ?? EInvoiceSourceFormat.Unknown,
            Profile = document?.Specification,
            FileName = $"b2brouter-{id}" + (file.AsSpan().StartsWith("%PDF"u8) ? ".pdf" : ".xml"),
            File = file,
            Status = document == null ? IncomingEInvoiceStatus.NeedsALook : IncomingEInvoiceStatus.New
        };
    }

    private static DateTime? Date(JsonNode? node) =>
        DateTime.TryParseExact(Text(node), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    private static string Digits(string? value) => value == null ? string.Empty : new string(value.Where(char.IsAsciiDigit).ToArray());
}
