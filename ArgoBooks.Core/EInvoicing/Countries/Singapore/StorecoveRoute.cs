using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using static ArgoBooks.Core.EInvoicing.Singapore.StorecoveMessages;

namespace ArgoBooks.Core.EInvoicing.Singapore;

/// <summary>
/// InvoiceNow through the business's own Storecove account: sends PINT SG invoices and credit notes, follows IRAS's answer to their data,
/// passes IRAS the data of sales and purchases made outside the network, and fetches what suppliers send.
/// </summary>
public sealed class StorecoveRoute(EInvoiceRouteContext context, Services.SalesTax.SalesTaxRulesService? rules = null) : IEInvoiceRoute, IEInvoiceRejectsIncoming, IEInvoiceRouteChores
{
    /// <summary>The follow-up that watches IRAS's answer to a delivered invoice's data.</summary>
    public const string IrasFollowUp = "storecove-iras";

    public const string ProviderName = "Storecove";
    private const string Scheme = "SG:UEN";
    private const string SuperScheme = "iso6523-actorid-upis";

    private static readonly TimeSpan IrasWatchFor = TimeSpan.FromDays(7);
    private static readonly TimeSpan IrasWatchEvery = TimeSpan.FromHours(1);
    private static readonly TimeSpan PeppolIdCheckEvery = TimeSpan.FromHours(1);
    private static readonly TimeSpan IrasDataEvery = TimeSpan.FromMinutes(15);
    private const int QueueLimit = 100;
    private const int SubmissionsPerPass = 50;
    private const int ChecksPerPass = 20;

    // The last time each open company checked its Peppol ID and its IRAS data, kept in memory so a check doesn't mark the file changed.
    private static readonly ConditionalWeakTable<CompanyData, StrongBox<(DateTime PeppolId, DateTime IrasAsked, DateTime IrasData)>> LastChecks = new();

    private bool _noted;

    private string? Key => context.Credentials.AccessPointApiKey?.Trim() is { Length: > 0 } key ? key : null;
    private SingaporeEInvoiceSettings? Singapore => context.Settings as SingaporeEInvoiceSettings;
    private DateTime Now => context.Clock.GetUtcNow().UtcDateTime;
    private DateTime Today => context.Clock.GetLocalNow().Date;
    private string? Uen => SingaporeIds.Uen(context.Company.Settings.Company.EInvoicing?.LegalRegistrationId);
    private long? EntityId => long.TryParse(Singapore?.LegalEntityId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;

    public async Task<EInvoiceConnectionResult> TestConnectionAsync(CancellationToken cancellationToken)
    {
        if (Key is not { } key)
            return Failed(KeyMissing);
        if (Uen is not { } uen || Singapore is not { } singapore)
            return Failed(UenMissing);
        try
        {
            var client = new StorecoveClient(context.Http, key);
            var (entity, problem) = await LegalEntityAsync(client, cancellationToken);
            if (entity == null)
                return Failed(problem ?? CompanyRefused);

            var identifier = Identifier(entity, uen);
            var status = CorppassStatus(identifier);
            if (identifier != null && status is "corppass_failed" or "corppass_cancelled")
            {
                await client.DeleteAsync($"/legal_entities/{singapore.LegalEntityId}/peppol_identifiers/{SuperScheme}/{Esc(Scheme)}/{Esc(Text(identifier["identifier"]) ?? uen)}",
                    cancellationToken);
                identifier = null;
                if (!HasAdmin())
                {
                    singapore.PeppolIdActive = false;
                    return Connection(AdminRefused);
                }
            }

            var asked = false;
            if (identifier == null)
            {
                singapore.PeppolIdActive = false;
                if (!HasAdmin())
                    return Connection(NeedAdmin);
                var made = await client.PostAsync($"/legal_entities/{singapore.LegalEntityId}/peppol_identifiers", new JsonObject
                {
                    ["identifier"] = SingaporeIds.PeppolValue(uen), ["scheme"] = Scheme, ["superscheme"] = SuperScheme,
                    ["corppass"] = new JsonObject
                    {
                        ["flow_type"] = "corppass_flow_email", ["signer_name"] = context.Credentials.CorppassAdminName, ["signer_email"] = context.Credentials.CorppassAdminEmail
                    }
                }, cancellationToken);
                if (StorecoveClient.IsKeyProblem(made))
                    return Failed(KeyRefused);
                if (!made.Ok)
                    return Failed(StorecoveClient.IsPassing(made) ? Unreachable : PeppolIdRefused);
                identifier = made.Json as JsonObject;
                status = CorppassStatus(identifier);
                asked = true;
            }

            singapore.PeppolIdActive = IsActive(status);
            if (!singapore.PeppolIdActive)
                return Connection(asked ? AdminAsked : AdminStillToAuthorise);
            if (await AskIrasAsync(client, singapore, uen, cancellationToken))
                return Connection(ConnectedIrasAsked);
            return Connection(Connected);
        }
        catch (StorecoveUnreachableException)
        {
            return Failed(Unreachable);
        }
    }

    public async Task<EInvoiceRouteResult> SendAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        if (record.Ids.AccessPointId != null)
            return await PollAsync(submission, cancellationToken);
        if (Usable() is { } waiting)
            return waiting;
        if (submission.Document.Buyer.ElectronicAddress is not { Value.Length: > 0 } buyer)
            return Rejected([Problem(null, null, DeliveryFailed, DeliveryFailedStep)], null);

        var uuid = record.Ids.Uuid ?? submission.Document.Country.Singapore?.Uuid
                   ?? SingaporeIds.NameGuid(SingaporeIds.CompanyKey(context.Company), submission.Document.TypeCode, submission.Document.Number);
        // A retry after a lost answer repeats the key, so it can't deliver twice; each send after a rejection has a key of its own.
        var attempt = record.History.Count(h => h.State == EInvoiceHistoryState.Failed).ToString(CultureInfo.InvariantCulture);
        try
        {
            var answer = await new StorecoveClient(context.Http, Key!).PostAsync("/document_submissions", new JsonObject
            {
                ["legalEntityId"] = EntityId!.Value,
                ["idempotencyGuid"] = SingaporeIds.NameGuid(uuid, "delivery", attempt),
                ["routing"] = new JsonObject { ["eIdentifiers"] = new JsonArray(new JsonObject { ["scheme"] = Scheme, ["id"] = buyer.Value }) },
                ["document"] = new JsonObject
                {
                    ["documentType"] = "invoice",
                    ["rawDocumentData"] = new JsonObject { ["document"] = Convert.ToBase64String(submission.File.Content), ["parseStrategy"] = "ubl" }
                }
            }, cancellationToken);
            if (Passing(answer) is { } stop)
                return stop;
            if (!answer.Ok || Text(answer.Json?["guid"]) is not { } guid)
                return Rejected(Refusal(answer), null);
            record.Ids.AccessPointId = guid;
            return new EInvoiceRouteResult
            {
                Status = EInvoiceStatus.Sending, CheckAgainAfter = TimeSpan.FromMinutes(1), HistoryText = SentToStorecove,
                Ids = new EInvoiceIdentifiers { AccessPointId = guid, ProviderName = ProviderName, Uuid = uuid }
            };
        }
        catch (StorecoveUnreachableException ex)
        {
            return Retry(ex.Message);
        }
    }

    public async Task<EInvoiceRouteResult> PollAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        if (record.Ids.AccessPointId is not { } id)
            return await SendAsync(submission, cancellationToken);
        if (Key is not { } key)
            return Wait(WaitingForKey, "No Storecove API key.");
        var ids = new EInvoiceIdentifiers { AccessPointId = id, ProviderName = ProviderName };
        if (TakeEvents(id) is { Count: > 0 } failures)
        {
            // The failed delivery's id is let go, so the invoice can be sent again once it is fixed.
            record.Ids.AccessPointId = null;
            return Rejected(failures.Select(f => Problem(null, f.Text, DeliveryFailed, DeliveryFailedStep)).ToList(), null);
        }
        try
        {
            var evidence = await new StorecoveClient(context.Http, key).GetAsync($"/document_submissions/{Esc(id)}/evidence/sending", cancellationToken);
            if (evidence.Ok)
            {
                return new EInvoiceRouteResult
                {
                    Status = EInvoiceStatus.Accepted, HistoryText = Delivered, Ids = ids, FollowUps = Singapore is { SendToIras: true } ? [IrasFollowUp] : []
                };
            }
            if (evidence.Status == HttpStatusCode.NotFound)
            {
                var waited = Now - (record.SentAt ?? Now);
                var next = waited < TimeSpan.FromMinutes(10) ? TimeSpan.FromMinutes(1) : waited < TimeSpan.FromHours(1) ? TimeSpan.FromMinutes(5) : TimeSpan.FromHours(1);
                return new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, CheckAgainAfter = next, Ids = ids };
            }
            return Passing(evidence) ?? Retry($"Storecove answered {(int)evidence.Status} for submission {id}.");
        }
        catch (StorecoveUnreachableException ex)
        {
            return Retry(ex.Message);
        }
    }

    /// <summary>Watches IRAS's answer to a delivered invoice's data, noting it once on the invoice and in what the business sent IRAS.</summary>
    public async Task<EInvoiceRouteResult> FollowUpAsync(EInvoiceSubmission submission, string followUp, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        var done = new EInvoiceRouteResult { Status = record.Status };
        if (followUp != IrasFollowUp || record.Ids.AccessPointId is not { } id || Key is not { } key)
            return done;
        var watching = Now - (record.SentAt ?? record.IssuedAt ?? Now) < IrasWatchFor;
        var again = new EInvoiceRouteResult { Status = record.Status, CheckAgainAfter = IrasWatchEvery };
        if (TakeEvents(id, failedOnly: true) is { Count: > 0 } refused)
        {
            record.Ids.IrasStatus = nameof(IrasDataStatus.Rejected);
            NoteIras(id, IrasDataStatus.Rejected, refused[0].Text);
            return new EInvoiceRouteResult { Status = record.Status, HistoryText = IrasRejected };
        }
        try
        {
            var evidence = await new StorecoveClient(context.Http, key).GetAsync($"/document_submissions/{Esc(id)}/evidence/clearing", cancellationToken);
            if (evidence.Ok)
            {
                record.Ids.IrasStatus = nameof(IrasDataStatus.Successful);
                NoteIras(id, IrasDataStatus.Successful, null);
                return new EInvoiceRouteResult { Status = record.Status, HistoryText = IrasReceived };
            }
            record.Ids.IrasStatus ??= nameof(IrasDataStatus.Processing);
            return watching ? again : done;
        }
        catch (StorecoveUnreachableException)
        {
            return watching ? again : done;
        }
    }

    public async Task<IReadOnlyList<IncomingEInvoice>> FetchIncomingAsync(DateTime since, CancellationToken cancellationToken)
    {
        if (Key is not { } key)
            return [];
        return await DrainAsync(new StorecoveClient(context.Http, key), keepIncoming: true, cancellationToken);
    }

    /// <summary>Tells the supplier, through Storecove, that the business refuses their invoice, as a Peppol invoice response.</summary>
    public async Task<EInvoiceConnectionResult> RejectIncomingAsync(IncomingEInvoice item, string reason, CancellationToken cancellationToken)
    {
        if (Key is not { } key)
            return Failed(KeyMissing);
        if (item.SystemId is not { } id)
            return Failed(RejectNotPossible);
        try
        {
            var answer = await new StorecoveClient(context.Http, key).PostAsync("/document_submissions", new JsonObject
            {
                ["forDocumentGuid"] = id,
                ["idempotencyGuid"] = Guid.NewGuid().ToString(),
                ["document"] = new JsonObject
                {
                    ["documentType"] = "invoice_response",
                    ["invoiceResponse"] = new JsonObject
                    {
                        ["responseCode"] = "RE",
                        ["clarifications"] = new JsonArray(new JsonObject
                        {
                            ["clarificationCodeType"] = "OPStatusReason", ["clarificationCode"] = "OTH",
                            ["clarification"] = string.IsNullOrWhiteSpace(reason) ? "Refused" : reason.Trim()
                        })
                    }
                }
            }, cancellationToken);
            if (answer.Ok)
                return new EInvoiceConnectionResult { Ok = true, Summary = RejectSent };
            return Failed(StorecoveClient.IsKeyProblem(answer) ? KeyRefused : RejectNotPossible);
        }
        catch (StorecoveUnreachableException)
        {
            return Failed(Unreachable);
        }
    }

    /// <summary>Reads what Storecove reported, watches the Peppol ID until it is authorised, and passes IRAS the data it is owed.</summary>
    public async Task<bool> RunChoresAsync(CancellationToken cancellationToken)
    {
        if (Singapore is not { Enabled: true } singapore || Key is not { } key || EntityId == null)
            return false;
        var client = new StorecoveClient(context.Http, key);
        var changed = false;
        try
        {
            var found = await DrainAsync(client, singapore.FetchIncoming, cancellationToken);
            changed |= AddIncoming(found) | _noted;

            var last = LastChecks.GetOrCreateValue(context.Company);
            if (!singapore.PeppolIdActive && Now - last.Value.PeppolId >= PeppolIdCheckEvery && Uen is { } uen)
            {
                last.Value = last.Value with { PeppolId = Now };
                var (entity, _) = await LegalEntityAsync(client, cancellationToken, create: false);
                if (entity != null && IsActive(CorppassStatus(Identifier(entity, uen))))
                {
                    singapore.PeppolIdActive = true;
                    changed = true;
                }
            }

            changed |= ForgetAdminOnceAuthorised(singapore);
            if (!singapore.SendToIras || !singapore.PeppolIdActive || Uen is not { } own)
                return changed;
            if (Now - last.Value.IrasAsked >= PeppolIdCheckEvery)
            {
                last.Value = last.Value with { IrasAsked = Now };
                changed |= await AskIrasAsync(client, singapore, own, cancellationToken);
            }
            if (Now - last.Value.IrasData >= IrasDataEvery)
            {
                last.Value = last.Value with { IrasData = Now };
                changed |= await PassIrasDataAsync(client, singapore, cancellationToken);
            }
            return changed | ForgetAdminOnceAuthorised(singapore);
        }
        catch (StorecoveUnreachableException)
        {
            return changed;
        }
    }

    /// <summary>Sends IRAS the data of sales and purchases outside the network, takes back what left the books, and follows what went.</summary>
    internal async Task<bool> PassIrasDataAsync(StorecoveClient client, SingaporeEInvoiceSettings singapore, CancellationToken cancellationToken)
    {
        // Without the GST registration there is no plan to compare with, and what IRAS already has stays as it is.
        if (IrasDataPlan.RequirementStart(context.Company) is not { } from || Services.DueDates.SgGstDueDates.RegistrationOf(context.Company) == null)
            return false;
        var through = Today.AddDays(-1);
        var sent = context.Company.IrasData ??= [];
        var changed = false;
        var budget = SubmissionsPerPass;
        var justSent = new HashSet<string>(StringComparer.Ordinal);
        var plan = IrasDataPlan.For(context.Company, from, through, rules).OrderBy(i => i.Submission.DocumentDate).ToList();
        var stopped = false;
        foreach (var item in plan)
        {
            var wanted = item.Submission;
            var had = sent.FirstOrDefault(s => s.Id == wanted.Id);
            if (wanted.Kind == IrasDataKind.SaleOnNetwork)
            {
                // What went outside the network before the delivery is taken back, unless the delivery carried the same UUID and so replaced it.
                if (had is { Kind: not IrasDataKind.SaleOnNetwork } && CanTakeBack(had) && had.Uuid != TrackedUuid(item))
                {
                    if (budget-- <= 0 || !await SendIrasAsync(client, Withdrawal(had), had, sent, justSent, cancellationToken))
                    {
                        stopped = true;
                        break;
                    }
                    had = sent.First(s => s.Id == wanted.Id);
                }
                changed |= Track(item, had, sent);
                continue;
            }
            if (had != null && (had.AccessPointId != null || had.Status == IrasDataStatus.Rejected) && !item.DiffersFrom(had))
                continue;
            if (budget-- <= 0)
            {
                stopped = true;
                break;
            }
            wanted.Uuid = had?.Uuid is { Length: > 0 } kept ? kept : wanted.Uuid is { Length: > 0 } own ? own : SingaporeIds.NameGuid(SingaporeIds.CompanyKey(context.Company), wanted.Id);
            wanted.Revision = had == null ? 0 : had.Revision + 1;
            if (!await SendIrasAsync(client, item, had, sent, justSent, cancellationToken))
            {
                stopped = true;
                break;
            }
            changed = true;
        }

        // A sale or purchase IRAS has that has since left the books, or moved out of the requirement's dates, goes again with nothing in it.
        var planned = plan.Select(i => i.Submission.Id).ToHashSet(StringComparer.Ordinal);
        List<IrasDataSubmission> gone = stopped ? [] : sent.Where(s => s.Kind != IrasDataKind.SaleOnNetwork && !planned.Contains(s.Id) && s.DocumentDate.Date <= through
                                                  && CanTakeBack(s) && !justSent.Contains(s.Id)).ToList();
        foreach (var left in gone)
        {
            if (budget-- <= 0 || !await SendIrasAsync(client, Withdrawal(left), left, sent, justSent, cancellationToken))
                break;
            changed = true;
        }

        var checks = 0;
        foreach (var waiting in sent.Where(s => s.Kind != IrasDataKind.SaleOnNetwork && s.AccessPointId != null && !justSent.Contains(s.Id)
                                                 && s.Status is IrasDataStatus.Received or IrasDataStatus.Processing).ToList())
        {
            if (checks++ >= ChecksPerPass)
                break;
            var evidence = await client.GetAsync($"/document_submissions/{Esc(waiting.AccessPointId!)}/evidence/clearing", cancellationToken);
            if (evidence.Ok)
            {
                waiting.Status = IrasDataStatus.Successful;
                singapore.CorppassAuthorisedOn ??= Today;
                changed = true;
            }
            else if (evidence.Status == HttpStatusCode.NotFound && waiting.Status == IrasDataStatus.Received)
            {
                waiting.Status = IrasDataStatus.Processing;
                changed = true;
            }
            else if (StorecoveClient.IsPassing(evidence) || StorecoveClient.IsKeyProblem(evidence))
                break;
        }
        return changed;
    }

    /// <summary>Posts one submission and keeps what Storecove answered in place of the one it replaces; false when Storecove can't be used now.</summary>
    private async Task<bool> SendIrasAsync(StorecoveClient client, IrasDataItem item, IrasDataSubmission? had, List<IrasDataSubmission> sent,
        HashSet<string> justSent, CancellationToken cancellationToken)
    {
        var wanted = item.Submission;
        var selfBilled = wanted.SelfBilled || (wanted.Kind == IrasDataKind.PurchaseOnNetwork && (item.ReceivedId == null || had?.SelfBilled == true));
        var answer = await client.PostAsync("/document_submissions", Submission(item, wanted.Uuid, selfBilled), cancellationToken);
        if (!answer.Ok && wanted.Kind == IrasDataKind.PurchaseOnNetwork && !selfBilled && answer.Status == HttpStatusCode.UnprocessableEntity)
        {
            // Storecove refuses to report a received invoice whose GST codes have no purchase code, which then goes as a self-billed purchase.
            selfBilled = true;
            answer = await client.PostAsync("/document_submissions", Submission(item, wanted.Uuid, selfBilled: true), cancellationToken);
        }
        if (StorecoveClient.IsKeyProblem(answer) || StorecoveClient.IsPassing(answer))
            return false;
        wanted.SelfBilled = selfBilled;
        wanted.SubmittedAt = Now;
        wanted.AccessPointId = answer.Ok ? Text(answer.Json?["guid"]) : null;
        wanted.Status = answer.Ok ? IrasDataStatus.Received : IrasDataStatus.Rejected;
        wanted.Problem = answer.Ok ? null : Said(answer);
        justSent.Add(wanted.Id);
        if (had != null)
            sent[sent.IndexOf(had)] = wanted;
        else
            sent.Add(wanted);
        return true;
    }

    /// <summary>True for data IRAS received that a correction under its UUID can take back; a reported received invoice has the supplier's UUID, not the business's.</summary>
    private static bool CanTakeBack(IrasDataSubmission submission) =>
        submission.AccessPointId != null && submission.Status != IrasDataStatus.Rejected && (submission.Amount != 0 || submission.Gst != 0)
        && (submission.Kind != IrasDataKind.PurchaseOnNetwork || submission.SelfBilled);

    /// <summary>The submission with nothing in it, under its UUID, which takes back what IRAS had.</summary>
    private static IrasDataItem Withdrawal(IrasDataSubmission submission) => new(new IrasDataSubmission
    {
        Id = submission.Id, Kind = submission.Kind, RecordIds = [.. submission.RecordIds], DocumentDate = submission.DocumentDate,
        DocumentNumber = submission.DocumentNumber, Party = submission.Party, PartyUen = submission.PartyUen, GstCode = submission.GstCode,
        Uuid = submission.Uuid, Revision = submission.Revision + 1, SelfBilled = submission.SelfBilled
    }, [new IrasDataLine(submission.GstCode, 0m, 0m)], submission.PartyUen, null);

    private string? TrackedUuid(IrasDataItem item) =>
        context.Company.Invoices.FirstOrDefault(i => i.Id == item.Submission.RecordIds.FirstOrDefault())?.EInvoice?.Ids.Uuid ?? item.Submission.Uuid;

    /// <summary>Keeps what Storecove passed to IRAS with a delivered invoice, with IRAS's answer as the invoice's follow-up last found it.</summary>
    private bool Track(IrasDataItem item, IrasDataSubmission? had, List<IrasDataSubmission> sent)
    {
        var invoiceId = item.Submission.RecordIds.FirstOrDefault();
        var record = context.Company.Invoices.FirstOrDefault(i => i.Id == invoiceId)?.EInvoice;
        var status = Enum.TryParse<IrasDataStatus>(record?.Ids.IrasStatus, out var said) ? said : IrasDataStatus.Received;
        if (had is { Kind: IrasDataKind.SaleOnNetwork })
        {
            if (had.Status == status)
                return false;
            had.Status = status;
            return true;
        }
        item.Submission.AccessPointId = record?.Ids.AccessPointId;
        item.Submission.Uuid = record?.Ids.Uuid ?? item.Submission.Uuid;
        item.Submission.Status = status;
        item.Submission.SubmittedAt = record?.SentAt;
        item.Submission.Revision = had == null ? 0 : had.Revision + 1;
        if (had != null)
            sent[sent.IndexOf(had)] = item.Submission;
        else
            sent.Add(item.Submission);
        return true;
    }

    /// <summary>The submission Storecove clears with IRAS without sending it to anyone: a sale outside the network, a purchase, or a received invoice reported.</summary>
    internal JsonObject Submission(IrasDataItem item, string uuid, bool selfBilled)
    {
        var data = item.Submission;
        // A retry after a lost answer repeats the key; each version of the data under the UUID has its own, so a change back is sent again.
        var key = SingaporeIds.NameGuid([uuid, data.Revision.ToString(CultureInfo.InvariantCulture), data.Amount.ToString(CultureInfo.InvariantCulture),
            data.Gst.ToString(CultureInfo.InvariantCulture), data.GstCode, data.Party, data.DocumentNumber, selfBilled ? "self" : "",
            .. item.Lines.Select(l => $"{l.GstCode}:{l.Amount.ToString(CultureInfo.InvariantCulture)}:{l.Gst.ToString(CultureInfo.InvariantCulture)}")]);
        if (data.Kind == IrasDataKind.PurchaseOnNetwork && item.ReceivedId != null && !selfBilled)
        {
            return new JsonObject
            {
                ["forDocumentGuid"] = item.ReceivedId, ["idempotencyGuid"] = key,
                ["document"] = new JsonObject { ["documentType"] = "invoice_report", ["invoiceReport"] = new JsonObject { ["action"] = "send" } }
            };
        }

        var purchase = data.Kind is IrasDataKind.PurchaseOnNetwork or IrasDataKind.PurchaseOffNetwork;
        var person = data.Party == SingaporeIds.Unnamed;
        var lines = new JsonArray();
        var subtotals = new JsonArray();
        var number = 1;
        foreach (var line in item.Lines)
        {
            var category = line.GstCode switch { "ZR" => "zero_rated", "ES33" => "regulation33_exempt", _ => "standard" };
            var rate = line.Amount != 0 && line.Gst != 0 ? Math.Round(line.Gst / line.Amount * 100m, 0, MidpointRounding.AwayFromZero)
                : line.Amount == 0 && category == "standard" ? StandardRate(data.DocumentDate) : 0m;
            lines.Add(new JsonObject
            {
                ["lineId"] = (number++).ToString(CultureInfo.InvariantCulture), ["description"] = data.DocumentNumber, ["amountExcludingVat"] = line.Amount,
                ["tax"] = new JsonObject { ["percentage"] = rate, ["category"] = category, ["country"] = "SG" }
            });
            subtotals.Add(new JsonObject
            {
                ["percentage"] = rate, ["category"] = category, ["country"] = "SG", ["taxableAmount"] = line.Amount, ["taxAmount"] = line.Gst
            });
        }

        var party = new JsonObject { ["party"] = new JsonObject { ["companyName"] = data.Party, ["address"] = new JsonObject { ["country"] = "SG" } } };
        if (item.PartyUen is { } uen)
            party["publicIdentifiers"] = new JsonArray(new JsonObject { ["scheme"] = Scheme, ["id"] = SingaporeIds.PeppolValue(uen) });
        var invoice = new JsonObject
        {
            ["invoiceNumber"] = data.DocumentNumber,
            ["issueDate"] = data.DocumentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["documentCurrencyCode"] = "SGD",
            ["documentUuid"] = uuid,
            ["taxSystem"] = "tax_line_percentages",
            ["x2y"] = person ? (data.RecordIds.Count > 1 || data.Id.StartsWith("IRAS-DAY-", StringComparison.Ordinal) ? "b2c_point_of_sale" : "b2c") : "b2b",
            ["accountingCustomerParty"] = party,
            ["invoiceLines"] = lines,
            ["taxSubtotals"] = subtotals,
            ["amountIncludingVat"] = data.Amount + data.Gst
        };
        if (purchase)
            invoice["selfBillingMode"] = true;
        return new JsonObject
        {
            ["legalEntityId"] = EntityId!.Value, ["idempotencyGuid"] = key,
            ["routing"] = new JsonObject { ["clearWithoutSending"] = true, ["eIdentifiers"] = new JsonArray() },
            ["document"] = new JsonObject { ["documentType"] = "invoice", ["invoice"] = invoice }
        };
    }

    /// <summary>
    /// Reads Storecove's queue of webhooks: suppliers' invoices come back, reports on sent documents are kept for their next check.
    /// A supplier's invoice stays at the head of the queue until the company file holding it is saved, so closing without saving can't lose it.
    /// </summary>
    private async Task<List<IncomingEInvoice>> DrainAsync(StorecoveClient client, bool keepIncoming, CancellationToken cancellationToken)
    {
        var found = new List<IncomingEInvoice>();
        for (var i = 0; i < QueueLimit; i++)
        {
            var next = await client.GetAsync("/webhook_instances/", cancellationToken);
            if (next.Status == HttpStatusCode.NoContent || !next.Ok || Text(next.Json?["guid"]) is not { } guid)
                break;
            var body = Parse(Text(next.Json?["body"]));
            if (body != null && Text(body["document_guid"]) is { } received)
            {
                if (keepIncoming)
                {
                    if (context.Company.IncomingEInvoices?.Any(e => e.Country == EInvoiceCountry.Singapore && e.SystemId == received) != true)
                    {
                        var original = await client.GetAsync($"/received_documents/{Esc(received)}/original", cancellationToken);
                        if (original.Ok)
                            found.Add(Incoming(received, original.Body));
                        break;
                    }
                    if (context.Company.ChangesMade)
                        break;
                }
            }
            else if (body != null)
                _noted |= Note(body);
            await client.DeleteAsync($"/webhook_instances/{Esc(guid)}", cancellationToken);
        }
        return found;
    }

    /// <summary>Keeps a report on a sent document: a submission for IRAS is updated at once, a delivery waits for its invoice's next check.</summary>
    private bool Note(JsonObject body)
    {
        var id = Text(body["guid"]) ?? Text(body["document_submission_guid"]) ?? Text(body["submission_guid"]);
        if (id == null || Singapore is not { } singapore)
            return false;
        var said = Text(body["event"]) ?? Text(body["status"]) ?? Text(body["event_type"]) ?? string.Empty;
        var failed = said.Contains("fail", StringComparison.OrdinalIgnoreCase) || said.Contains("error", StringComparison.OrdinalIgnoreCase)
                     || said.Contains("reject", StringComparison.OrdinalIgnoreCase);
        var text = Text(body["details"]) ?? Text(body["message"]) ?? (body["errors"] is JsonNode errors ? errors.ToJsonString() : null) ?? said;
        if (context.Company.IrasData?.FirstOrDefault(s => s.AccessPointId == id && s.Kind != IrasDataKind.SaleOnNetwork) is { } submission)
        {
            if (!failed)
                return false;
            submission.Status = IrasDataStatus.Rejected;
            submission.Problem = text;
            return true;
        }
        if (!failed)
            return false;
        singapore.AccessPointEvents.Add(new AccessPointEvent { Id = id, Failed = true, Text = text, At = Now });
        return true;
    }

    /// <summary>Takes the failures Storecove reported for a sent document, so each is read once.</summary>
    private List<AccessPointEvent> TakeEvents(string id, bool failedOnly = false)
    {
        if (Singapore is not { } singapore)
            return [];
        var taken = singapore.AccessPointEvents.Where(e => e.Id == id && (e.Failed || !failedOnly)).ToList();
        singapore.AccessPointEvents.RemoveAll(taken.Contains);
        return taken.Where(e => e.Failed).ToList();
    }

    private void NoteIras(string accessPointId, IrasDataStatus status, string? problem)
    {
        if (context.Company.IrasData?.FirstOrDefault(s => s.AccessPointId == accessPointId) is not { } submission)
            return;
        submission.Status = status;
        submission.Problem = problem;
        if (status == IrasDataStatus.Successful && Singapore is { } singapore)
            singapore.CorppassAuthorisedOn ??= Today;
    }

    private bool AddIncoming(List<IncomingEInvoice> found)
    {
        var incoming = context.Company.IncomingEInvoices ??= [];
        var added = false;
        foreach (var invoice in found.Where(f => !incoming.Any(i => i.Country == EInvoiceCountry.Singapore && i.SystemId == f.SystemId)))
        {
            incoming.Add(invoice);
            added = true;
        }
        return added;
    }

    /// <summary>Asks Storecove to email the Corppass Admin to authorise the IRAS data, once; true when it asked now.</summary>
    private async Task<bool> AskIrasAsync(StorecoveClient client, SingaporeEInvoiceSettings singapore, string uen, CancellationToken cancellationToken)
    {
        if (!singapore.SendToIras || singapore.CorppassAuthorisedOn != null || singapore.IrasRequestedOn != null || !HasAdmin())
            return false;
        var asked = await client.PostAsync($"/legal_entities/{singapore.LegalEntityId}/c5/iras/email/activate", new JsonObject
        {
            ["email"] = context.Credentials.CorppassAdminEmail, ["name"] = context.Credentials.CorppassAdminName,
            ["identifier"] = SingaporeIds.PeppolValue(uen), ["scheme"] = Scheme, ["superscheme"] = SuperScheme
        }, cancellationToken);
        if (!asked.Ok)
            return false;
        singapore.IrasRequestedOn = Today;
        return true;
    }

    /// <summary>The business's legal entity at Storecove: the saved one, or a new one made from the company's details when none is saved yet.</summary>
    private async Task<(JsonObject? Entity, string? Problem)> LegalEntityAsync(StorecoveClient client, CancellationToken cancellationToken, bool create = true)
    {
        var singapore = Singapore!;
        if (EntityId is { } saved)
        {
            var one = await client.GetAsync($"/legal_entities/{saved}", cancellationToken);
            if (one.Ok && one.Json is JsonObject entity)
                return (entity, null);
            if (StorecoveClient.IsKeyProblem(one))
                return (null, KeyRefused);
            if (one.Status != HttpStatusCode.NotFound)
                throw new StorecoveUnreachableException($"Storecove answered {(int)one.Status} for legal entity {saved}.");
        }
        if (!create)
            return (null, null);

        var company = context.Company.Settings.Company;
        if (string.IsNullOrWhiteSpace(company.Address) || string.IsNullOrWhiteSpace(company.PostalCode))
            return (null, AddressMissing);
        var made = await client.PostAsync("/legal_entities", new JsonObject
        {
            ["party_name"] = company.Name, ["line1"] = company.Address!.Trim(), ["city"] = string.IsNullOrWhiteSpace(company.City) ? "Singapore" : company.City.Trim(),
            ["zip"] = company.PostalCode!.Trim(), ["country"] = "SG", ["tenant_id"] = context.Company.Settings.CompanyId ?? company.Name,
            ["public"] = true, ["advertisements"] = new JsonArray("invoice", "invoice_response"), ["acts_as_sender"] = true, ["acts_as_receiver"] = true,
            ["tax_registered"] = !string.IsNullOrWhiteSpace(EInvoiceSettingsDraft.HomeRegistration(context.Company)?.Number)
        }, cancellationToken);
        if (StorecoveClient.IsKeyProblem(made))
            return (null, KeyRefused);
        if (StorecoveClient.IsPassing(made))
            throw new StorecoveUnreachableException($"Storecove answered {(int)made.Status} to the new legal entity.");
        if (!made.Ok || made.Json is not JsonObject created || Text(created["id"]) is not { } id)
            return (null, CompanyRefused);
        singapore.LegalEntityId = id;
        return (created, null);
    }

    private static JsonObject? Identifier(JsonObject entity, string uen) =>
        (entity["peppol_identifiers"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(i =>
            string.Equals(Text(i["scheme"]), Scheme, StringComparison.OrdinalIgnoreCase)
            && (Text(i["identifier"]) ?? string.Empty).ToUpperInvariant() is var value
            && (value == SingaporeIds.PeppolValue(uen) || value == uen));

    private static string? CorppassStatus(JsonObject? identifier) => identifier == null ? "none" : Text(identifier["corppass"]?["status"]);

    // An identifier without a Corppass process is one Storecove registered another way, such as in its own portal.
    private static bool IsActive(string? status) => status is null or "corppass_succeeded";

    private bool HasAdmin() =>
        !string.IsNullOrWhiteSpace(context.Credentials.CorppassAdminName) && context.Credentials.CorppassAdminEmail?.Contains('@') == true;

    /// <summary>Lets go of the Corppass Admin's name and email once they authorised both the Peppol ID and the IRAS data, which is all the access point needed them for.</summary>
    private bool ForgetAdminOnceAuthorised(SingaporeEInvoiceSettings singapore)
    {
        if (!singapore.PeppolIdActive || singapore.CorppassAuthorisedOn == null
            || (context.Credentials.CorppassAdminName == null && context.Credentials.CorppassAdminEmail == null))
            return false;
        context.Credentials.CorppassAdminName = null;
        context.Credentials.CorppassAdminEmail = null;
        return true;
    }

    private EInvoiceRouteResult? Usable()
    {
        if (Key == null || EntityId == null)
            return Wait(WaitingForKey, "No Storecove API key or legal entity.");
        if (Singapore is not { PeppolIdActive: true })
            return Wait(WaitingForPeppolId, "The Peppol ID isn't authorised yet.");
        return null;
    }

    private IncomingEInvoice Incoming(string id, byte[] file)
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
            Country = EInvoiceCountry.Singapore,
            Source = IncomingEInvoiceSource.TaxSystem,
            ReceivedAt = Now,
            SupplierName = document?.Seller.Name ?? string.Empty,
            SupplierTaxId = document?.Seller.VatId ?? document?.Seller.LegalRegistrationId?.Value,
            Number = document?.Number ?? string.Empty,
            IssueDate = document?.IssueDate.ToDateTime(TimeOnly.MinValue),
            DueDate = document?.DueDate?.ToDateTime(TimeOnly.MinValue),
            Total = document?.Totals.Payable ?? 0m,
            Currency = document?.Currency ?? "SGD",
            SystemId = id,
            Format = document?.Source?.Format ?? EInvoiceSourceFormat.Unknown,
            Profile = document?.Specification,
            FileName = $"storecove-{id}" + (file.AsSpan().StartsWith("%PDF"u8) ? ".pdf" : ".xml"),
            File = file,
            Status = document == null ? IncomingEInvoiceStatus.NeedsALook : IncomingEInvoiceStatus.New
        };
    }

    // A correction with nothing in it still names the standard rate, which the rules give for the document's date.
    private decimal StandardRate(DateTime date) =>
        new Services.SalesTax.TaxCodeCatalog(context.Company, rules).Resolve("SG:gst", date) is { } code
            ? Services.SalesTax.TaxPartMath.Tax(Services.SalesTax.TaxPartMath.Compute(code, 100m, false))
            : 9m;

    private static JsonObject? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        try
        {
            return JsonNode.Parse(text) as JsonObject;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private static string Esc(string value) => Uri.EscapeDataString(value);

    private static string? Text(JsonNode? node) => StorecoveAnswer.Text(node);

    private static EInvoiceRouteResult? Passing(StorecoveAnswer answer) =>
        StorecoveClient.IsKeyProblem(answer) ? Wait(KeyRefused, $"Storecove answered {(int)answer.Status}.")
        : StorecoveClient.IsPassing(answer) ? Retry($"Storecove answered {(int)answer.Status}.")
        : null;

    private static EInvoiceRouteResult Wait(string text, string error) =>
        new() { Status = EInvoiceStatus.WaitingToSend, TryAgain = true, HistoryText = text, Error = error };

    private static EInvoiceRouteResult Retry(string error) =>
        new() { Status = EInvoiceStatus.WaitingToSend, TryAgain = true, HistoryText = CouldNotReach, Error = error };

    private static EInvoiceRouteResult Rejected(List<EInvoiceProblem> problems, string? id) => new()
    {
        Status = EInvoiceStatus.Rejected, Problems = problems, Ids = id == null ? null : new EInvoiceIdentifiers { AccessPointId = id, ProviderName = ProviderName }
    };

    private static EInvoiceConnectionResult Connection(string summary) => new() { Ok = true, Summary = summary };

    private static EInvoiceConnectionResult Failed(string summary) => new() { Ok = false, Summary = summary };
}
