using System.Globalization;
using System.Security.Cryptography;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Services;
using static ArgoBooks.Core.EInvoicing.French.FrenchPlatformMessages;

namespace ArgoBooks.Core.EInvoicing.French;

/// <summary>The platform refused or couldn't answer a fetch, which keeps the last fetch time so nothing received meanwhile is skipped.</summary>
public sealed class FrenchPlatformException(string message) : Exception(message);

/// <summary>
/// Sends French e-invoices through the business's own platform account and follows their statuses; each hour it reads the status
/// feed, fetches supplier invoices and hands e-reporting over, and on every pass it sends the Encaissées recorded payments owe.
/// </summary>
public sealed class FranceRoute(EInvoiceRouteContext context) : IEInvoiceRoute, IEInvoiceBackgroundWork
{
    private static readonly TimeSpan ReadEvery = TimeSpan.FromHours(1);
    private static readonly TimeSpan WaitAfterFailure = TimeSpan.FromMinutes(15);
    private const int EventPages = 20;
    private const int IncomingPages = 10;
    private const int RemindDaysBefore = 3;

    private IFrenchPlatformApi? _api;

    private FranceEInvoiceSettings Settings => (FranceEInvoiceSettings)context.Settings;

    private IFrenchPlatformApi Api => _api ??= FrenchPlatformApis.For(context) ?? throw new InvalidOperationException("Argo has no client for this platform.");

    private DateTime Now => context.Clock.GetUtcNow().UtcDateTime;

    private DateTime LocalNow => context.Clock.GetLocalNow().DateTime;

    private bool HasCredentials => !string.IsNullOrWhiteSpace(Settings.ClientId) && !string.IsNullOrWhiteSpace(context.Credentials.FrenchPlatformSecret);

    public async Task<EInvoiceConnectionResult> TestConnectionAsync(CancellationToken cancellationToken)
    {
        if (!HasCredentials)
            return Failed(CredentialsMissing);
        var account = await Api.AccountAsync(cancellationToken);
        if (!account.Ok)
            return Failed(For(account));
        var found = account.Value!;
        if (found.VerificationFailed)
        {
            Settings.Verification = FrenchVerification.NotStarted;
            return Failed(VerificationFailed);
        }
        Settings.Verification = found.Verification;
        if (found.Verification != FrenchVerification.Verified)
            return new EInvoiceConnectionResult { Ok = true, Summary = VerificationPending };

        Settings.PlatformCompanyName = found.CompanyName;
        StartOverIfMoved(found);
        var siren = FrenchReports.OwnSiren(context.Company);
        if (found.Environment == EInvoiceEnvironment.Production && found.Siren is { Length: > 0 } held && siren != null && held != siren)
            return Failed(SirenMismatch);
        var summary = await ReceiveAsync(found.Environment, siren, cancellationToken) ?? (found.Environment == EInvoiceEnvironment.Production ? ConnectedLive : ConnectedSandbox);
        await SyncVatRegimeAsync(found, cancellationToken);
        return new EInvoiceConnectionResult { Ok = true, Environment = found.Environment, Summary = summary };
    }

    /// <summary>
    /// Reads the address the business receives at. In production a SIREN with no address is listed in the national directory at this
    /// platform, unless the directory already sends its invoices to another one or can't be read, which waits for the next hourly pass.
    /// Returns a line that replaces the plain summary, or null.
    /// </summary>
    private async Task<string?> ReceiveAsync(EInvoiceEnvironment environment, string? siren, CancellationToken cancellationToken)
    {
        var held = await Api.ReceivingAddressesAsync(cancellationToken);
        if (!held.Ok)
            return null;
        if ((held.Value!.FirstOrDefault(a => a.Live) ?? held.Value!.FirstOrDefault()) is { } address)
        {
            Settings.ReceivingAddress = address.Identifier;
            Settings.ReceivingSince = address.Since;
            return null;
        }
        if (environment != EInvoiceEnvironment.Production || siren == null)
            return null;

        var directory = await Api.LookUpAsync(siren, cancellationToken);
        if (!directory.Ok)
            return ReceivingNotChecked;
        if (directory.Value!.Any(e => e.IsActive && !e.Identifier.Contains('_')))
            return ReceivingElsewhere;
        var registered = await Api.RegisterReceivingAddressAsync(siren, DateOnly.FromDateTime(LocalNow), cancellationToken);
        if (!registered.Ok)
            return ReceivingNotRegistered;
        Settings.ReceivingAddress = registered.Value!.Identifier;
        Settings.ReceivingSince = registered.Value.Since ?? LocalNow.Date;
        return ReceivingRegistered;
    }

    // Event and invoice ids belong to one platform company, so another account's feed starts from its beginning.
    private void StartOverIfMoved(FrenchPlatformAccount account)
    {
        var owner = $"{account.Environment}:{account.Siren ?? account.CompanyName}";
        if (Settings.CursorsFor == owner)
            return;
        Settings.CursorsFor = owner;
        Settings.LastEventId = null;
        Settings.LastIncomingId = null;
        Settings.EventsReadAt = null;
        Settings.PlatformVatRegime = null;
        Settings.ReceivingAddress = null;
        Settings.ReceivingSince = null;
    }

    private string WantedRegime => Settings.VatRegime + (Settings.VatOnDebits ? "|debits" : "|receipts");

    /// <summary>Tells the platform the VAT regime when it holds another, which it needs to send e-reporting on the right calendar.</summary>
    private async Task<bool> SyncVatRegimeAsync(FrenchPlatformAccount? account, CancellationToken cancellationToken)
    {
        if (account is { VatRegime: { } held } && held == Settings.VatRegime && account.VatOnDebits == Settings.VatOnDebits
            || account == null && Settings.PlatformVatRegime == WantedRegime)
        {
            Settings.PlatformVatRegime = WantedRegime;
            return true;
        }
        var set = await Api.SetVatRegimeAsync(Settings.VatRegime, Settings.VatOnDebits, cancellationToken);
        if (set.Ok)
            Settings.PlatformVatRegime = WantedRegime;
        return set.Ok || !set.Passing;
    }

    public async Task<EInvoiceRouteResult> SendAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        if (Usable(record) is { } waiting)
            return waiting;

        // A fixed rejection goes again under its number as a new file, so its journey starts over; the history keeps the first one.
        if (record.France is { } before && (before.Has(FrenchStatuses.Rejected) || before.Has(FrenchStatuses.Inadmissible)))
            record.France = null;
        var track = record.France ??= new FrenchInvoiceTrack();
        track.RecipientAddress ??= FranceModule.RecipientAddress(submission.Document);
        track.ProcessingRule ??= "B2B";
        if (track.PlatformInvoiceId != null)
            return await PollAsync(submission, cancellationToken);

        // A sandbox invoice must never reach a real customer, and a real one must not end in the sandbox.
        var account = await Api.AccountAsync(cancellationToken);
        if (!account.Ok)
            return Stop(account);
        if (account.Value!.Verification != FrenchVerification.Verified)
            return Wait(WaitingForVerification, "The platform hasn't verified the business yet.");
        if (account.Value.Environment != record.Environment)
            return Wait(EnvironmentDoesNotMatch, "The platform account is for another system than the invoice.");

        // A crash or an unsaved company file can lose the platform's answer, so every first send asks first whether the file arrived.
        var externalId = ExternalId(submission);
        var earlier = await Api.FindSentAsync(externalId, SearchFrom(submission), cancellationToken);
        if (!earlier.Ok)
            return Stop(earlier);
        if (earlier.Value is { } arrived)
            return Taken(track, arrived, SentToPlatform);

        track.SendTriedAt = Now;
        var sent = await Api.SendInvoiceAsync(submission.File.Content, externalId, cancellationToken);
        if (sent.Ok)
            return Taken(track, sent.Value!, SentToPlatform);
        if (sent.Outcome != FrenchCallOutcome.Refused)
            return Stop(sent);
        track.Events.Add(new FrenchStatusEvent { Code = FrenchStatuses.Rejected, At = Now, By = FrenchStatusParty.SellerPlatform, Reason = sent.PlatformText });
        return new EInvoiceRouteResult
        {
            Status = EInvoiceStatus.Rejected, HistoryText = RejectedByPlatform,
            Problems = [Problem(sent.Status.ToString(CultureInfo.InvariantCulture), sent.PlatformText, FileRefused, FileRefusedStep)]
        };
    }

    public async Task<EInvoiceRouteResult> PollAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        if (record.France?.PlatformInvoiceId is not { } id)
            return await SendAsync(submission, cancellationToken);
        if (Usable(record) is { } waiting)
            return waiting;
        var events = await EventsOfAsync(id, cancellationToken);
        if (!events.Ok)
            return events.Outcome == FrenchCallOutcome.NotFound
                ? new EInvoiceRouteResult { Status = EInvoiceStatus.Rejected, Problems = [Problem("404", null, Missing, MissingStep)] }
                : Stop(events);
        Merge(record.France, events.Value!, Now);
        return Still(Outcome(record.France), TimeSpan.FromMinutes(5), StillChecking);
    }

    public async Task<IReadOnlyList<IncomingEInvoice>> FetchIncomingAsync(DateTime since, CancellationToken cancellationToken)
    {
        if (!HasCredentials || Settings.Verification != FrenchVerification.Verified)
            return [];
        var known = (context.Company.IncomingEInvoices ?? []).Where(i => i.Country == EInvoiceCountry.France && i.SystemId != null)
            .Select(i => i.SystemId!).ToHashSet(StringComparer.Ordinal);
        var found = new List<IncomingEInvoice>();
        var after = Settings.LastIncomingId;
        for (var page = 0; page < IncomingPages; page++)
        {
            var list = await Api.IncomingAsync(after, cancellationToken);
            if (!list.Ok)
                throw new FrenchPlatformException(For(list));
            foreach (var invoice in list.Value!.Invoices)
            {
                if (known.Add(invoice.Id))
                {
                    var file = await Api.DownloadAsync(invoice.Id, cancellationToken);
                    if (!file.Ok)
                        throw new FrenchPlatformException(For(file));
                    found.Add(Incoming(invoice, file.Value!));
                }
                after = invoice.Id;
            }
            if (!list.Value.More || list.Value.Invoices.Count == 0)
                break;
        }
        Settings.LastIncomingId = after;
        return found;
    }

    /// <summary>What the statuses gathered on an invoice mean for the record.</summary>
    internal static EInvoiceRouteResult Outcome(FrenchInvoiceTrack track)
    {
        switch (FrenchStatuses.StatusOf(track))
        {
            case EInvoiceStatus.Rejected:
                var rejection = track.Events.Last(e => e.Code is FrenchStatuses.Rejected or FrenchStatuses.Inadmissible);
                return new EInvoiceRouteResult
                {
                    Status = EInvoiceStatus.Rejected, HistoryText = RejectedByPlatform,
                    Problems = [Problem(rejection.ReasonCode ?? rejection.Code.ToString(CultureInfo.InvariantCulture), Said(rejection), PlatformRejected, PlatformRejectedStep)]
                };
            case EInvoiceStatus.RejectedByCustomer:
                var refusal = track.Events.Last(e => e.Code == FrenchStatuses.Refused);
                return new EInvoiceRouteResult
                {
                    Status = EInvoiceStatus.RejectedByCustomer, HistoryText = RefusedByCustomer,
                    Problems = [Problem(refusal.ReasonCode ?? "210", Said(refusal), CustomerRefused, CustomerRefusedStep, EInvoiceProblemSource.Customer)]
                };
            case EInvoiceStatus.Accepted:
                return new EInvoiceRouteResult { Status = EInvoiceStatus.Accepted, HistoryText = Deposited };
            default:
                return new EInvoiceRouteResult { Status = EInvoiceStatus.Sending };
        }
    }

    /// <summary>Adds the platform's events an invoice doesn't hold yet, and returns them.</summary>
    internal static List<FrenchStatusEvent> Merge(FrenchInvoiceTrack track, IEnumerable<FrenchPlatformEvent> events, DateTime now)
    {
        var added = new List<FrenchStatusEvent>();
        foreach (var item in events.OrderBy(e => e.At))
        {
            if (item.Code is not { } code || track.Events.Any(e => e.PlatformEventId == item.Id))
                continue;
            var carriesReason = code is FrenchStatuses.Rejected or FrenchStatuses.Inadmissible or FrenchStatuses.Refused or FrenchStatuses.Disputed
                or FrenchStatuses.Suspended or FrenchStatuses.PartlyApproved or FrenchStatuses.RoutingError;
            var status = new FrenchStatusEvent
            {
                Code = code,
                At = item.At == DateTime.MinValue ? now : item.At,
                By = PartyOf(code),
                PlatformEventId = item.Id,
                ReasonCode = item.ReasonCode,
                Reason = FrenchReasons.Label(item.ReasonCode) ?? (carriesReason ? item.Text : null),
                Note = item.Note,
                Amount = item.Amount,
                ByRate = item.ByRate
            };
            track.Events.Add(status);
            added.Add(status);
        }
        return added;
    }

    // Who sets each status in XP Z12-014: the platforms the file passes, the buyer on it, and the seller for Encaissée.
    private static FrenchStatusParty PartyOf(int code) => code switch
    {
        FrenchStatuses.Deposited or FrenchStatuses.Issued or FrenchStatuses.Rejected or FrenchStatuses.Inadmissible => FrenchStatusParty.SellerPlatform,
        FrenchStatuses.Received or FrenchStatuses.MadeAvailable or FrenchStatuses.RoutingError => FrenchStatusParty.BuyerPlatform,
        FrenchStatuses.Cashed or FrenchStatuses.Completed => FrenchStatusParty.Seller,
        FrenchStatuses.Endorsed => FrenchStatusParty.Agent,
        _ => FrenchStatusParty.Buyer
    };

    public async Task RunAsync(EInvoiceOutboxPass pass, bool now, CancellationToken cancellationToken)
    {
        if (!HasCredentials)
            return;
        var time = Now;
        if (!now && Settings.RetryAt is { } retry && time < retry)
            return;

        var ok = true;
        if (now || Settings.EventsReadAt is not { } read || time - read >= ReadEvery)
        {
            if (Settings.Verification != FrenchVerification.Verified)
                ok = await CheckVerificationAsync(pass, cancellationToken);
            if (Settings.Verification == FrenchVerification.Verified)
            {
                if (Settings.ReceivingAddress == null && Settings.Environment == EInvoiceEnvironment.Production)
                {
                    await ReceiveAsync(Settings.Environment, FrenchReports.OwnSiren(context.Company), cancellationToken);
                    pass.Changed |= Settings.ReceivingAddress != null;
                }
                ok &= await ReadEventsAsync(pass, cancellationToken);
                ok &= await SyncVatRegimeAsync(null, cancellationToken);
                ok &= await RefreshReportsAsync(pass, cancellationToken);
                ok &= await HandOverReportsAsync(pass, cancellationToken);
            }
            if (ok)
            {
                Settings.EventsReadAt = time;
                pass.Changed = true;
            }
        }
        if (Settings.Verification == FrenchVerification.Verified)
        {
            ok &= await CashAsync(pass, cancellationToken);
            ok &= await TellSuppliersAsync(pass, cancellationToken);
        }
        Remind(pass);
        Settings.RetryAt = ok ? null : time + WaitAfterFailure;
    }

    private async Task<bool> CheckVerificationAsync(EInvoiceOutboxPass pass, CancellationToken cancellationToken)
    {
        var account = await Api.AccountAsync(cancellationToken);
        if (!account.Ok)
            return !account.Passing;
        var was = Settings.Verification;
        Settings.Verification = account.Value!.VerificationFailed ? FrenchVerification.NotStarted : account.Value.Verification;
        if (Settings.Verification == FrenchVerification.Verified)
        {
            Settings.PlatformCompanyName = account.Value.CompanyName;
            StartOverIfMoved(account.Value);
            await ReceiveAsync(account.Value.Environment, FrenchReports.OwnSiren(context.Company), cancellationToken);
        }
        pass.Changed |= was != Settings.Verification;
        return true;
    }

    /// <summary>Reads every status event since the last one read and puts each on its invoice, sent or received.</summary>
    private async Task<bool> ReadEventsAsync(EInvoiceOutboxPass pass, CancellationToken cancellationToken)
    {
        var data = context.Company;
        var sent = Sent(data).Where(s => s.Record.France?.PlatformInvoiceId != null)
            .GroupBy(s => s.Record.France!.PlatformInvoiceId!).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
        var received = (data.IncomingEInvoices ?? []).Where(i => i.Country == EInvoiceCountry.France && i.SystemId != null)
            .GroupBy(i => i.SystemId!).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
        var after = Settings.LastEventId;
        for (var page = 0; page < EventPages; page++)
        {
            var events = await Api.EventsAsync(null, after, cancellationToken);
            if (!events.Ok)
                return !events.Passing;
            foreach (var group in events.Value!.Events.GroupBy(e => e.InvoiceId))
            {
                if (sent.TryGetValue(group.Key, out var document) && Merge(document.Record.France!, group, Now).Count > 0)
                    Decide(document, pass);
                else if (received.TryGetValue(group.Key, out var item))
                    Merge(item.France ??= new FrenchInvoiceTrack { PlatformInvoiceId = group.Key }, group, Now);
            }
            if (events.Value.Events.Count > 0)
                after = events.Value.Events[^1].Id;
            if (!events.Value.More || events.Value.Events.Count == 0)
                break;
        }
        if (after != Settings.LastEventId)
        {
            Settings.LastEventId = after;
            pass.Changed = true;
        }
        return true;
    }

    // A refusal or a late rejection of an invoice already accepted ends it, as the outbox does when it polls.
    private void Decide(SentDocument document, EInvoiceOutboxPass pass)
    {
        var record = document.Record;
        pass.Changed = true;
        if (record.Status is not (EInvoiceStatus.Accepted or EInvoiceStatus.AcceptedNotDelivered))
            return;
        var outcome = Outcome(record.France!);
        if (outcome.Status is not (EInvoiceStatus.Rejected or EInvoiceStatus.RejectedByCustomer))
            return;
        EInvoiceResults.Apply(record, outcome, Now, document.IssuedOn);
        pass.Rejections.Add(new EInvoiceRejection(document.Kind, document.Id, document.Number, EInvoiceCountry.France, outcome.Status));
    }

    /// <summary>Sends the Encaissée each recorded payment on a service invoice owes, so paying is enough wherever it is recorded.</summary>
    private async Task<bool> CashAsync(EInvoiceOutboxPass pass, CancellationToken cancellationToken)
    {
        var data = context.Company;
        foreach (var invoice in data.Invoices)
        {
            if (invoice.EInvoice is not { Country: EInvoiceCountry.France, Status: EInvoiceStatus.Accepted, France: { PlatformInvoiceId: { } id } track } record
                || track.Has(FrenchStatuses.Refused))
                continue;
            var payments = data.Payments.Where(p => p.InvoiceId == invoice.Id).ToList();
            if (Math.Abs(FrenchCashing.Received(payments) - FrenchStatuses.CashedSoFar(track)) < 0.01m)
                continue;
            var document = EInvoiceIssuer.DocumentFor(data, EInvoiceCountry.France, invoice, null);
            if (!FrenchCashing.Applies(Settings, document.Country.France?.Category ?? FranceModule.CategoryOf(document)))
                continue;
            foreach (var due in FrenchCashing.Due(payments, track, document, DateOnly.FromDateTime(LocalNow)))
            {
                var key = $"{invoice.Id}|{due.Day:yyyyMMdd}|{due.Amount.ToString(CultureInfo.InvariantCulture)}";
                if (Settings.RefusedStatuses.Contains(key))
                    continue;
                var status = FrenchCashing.Status(due, TimeOnly.FromDateTime(LocalNow));
                var posted = await Api.PostStatusAsync(id, status, document.Currency, cancellationToken);
                if (!posted.Ok)
                {
                    if (posted.Passing)
                        return false;
                    // A status the platform refuses stays refused, so it isn't sent again until the payments change.
                    Settings.RefusedStatuses.Add(key);
                    record.Log(Now, CashedRefused, EInvoiceHistoryState.Failed);
                    pass.Changed = true;
                    break;
                }
                status.PlatformEventId = posted.Value!.Id;
                track.Events.Add(status);
                record.Log(Now, due.Amount < 0 ? CashedTakenBack : CashedSent);
                pass.Changed = true;
            }
        }
        return true;
    }

    /// <summary>Tells each supplier, through the platforms, that their invoice was taken on (Prise en charge) and later that it was paid (Paiement transmis).</summary>
    private async Task<bool> TellSuppliersAsync(EInvoiceOutboxPass pass, CancellationToken cancellationToken)
    {
        var data = context.Company;
        foreach (var item in data.IncomingEInvoices ?? [])
        {
            if (item is not { Country: EInvoiceCountry.France, SystemId: { } id, France: { } track, ExpenseId: { } expenseId }
                || item.Status is not (IncomingEInvoiceStatus.AddedAsExpense or IncomingEInvoiceStatus.MatchedToExpense)
                || track.Has(FrenchStatuses.Refused))
                continue;
            var expense = data.Expenses.FirstOrDefault(e => e.Id == expenseId);
            FrenchStatusEvent? status = null;
            if (!track.Events.Any(e => e.Code is >= FrenchStatuses.TakenOn and <= FrenchStatuses.PaymentSent))
                status = new FrenchStatusEvent { Code = FrenchStatuses.TakenOn, At = LocalNow, By = FrenchStatusParty.Buyer };
            else if (expense is { IsPaid: true } && !track.Has(FrenchStatuses.PaymentSent)
                     && track.Latest?.Code is not (FrenchStatuses.Disputed or FrenchStatuses.Suspended))
                status = new FrenchStatusEvent
                {
                    Code = FrenchStatuses.PaymentSent, At = (expense.CashDate ?? LocalNow.Date).Date.Add(LocalNow.TimeOfDay), By = FrenchStatusParty.Buyer,
                    Amount = item.Total
                };
            if (status == null)
                continue;
            var key = $"{item.Id}|{status.Code}";
            if (Settings.RefusedStatuses.Contains(key))
                continue;
            var posted = await Api.PostStatusAsync(id, status, item.Currency, cancellationToken);
            if (!posted.Ok)
            {
                if (posted.Passing)
                    return false;
                Settings.RefusedStatuses.Add(key);
                continue;
            }
            status.PlatformEventId = posted.Value!.Id;
            track.Events.Add(status);
            pass.Changed = true;
        }
        return true;
    }

    private async Task<bool> RefreshReportsAsync(EInvoiceOutboxPass pass, CancellationToken cancellationToken)
    {
        if (!Settings.Reports.Any(r => r.State == FrenchReportState.Sent))
            return true;
        var declarations = await Api.DeclarationsAsync(cancellationToken);
        if (!declarations.Ok)
            return !declarations.Passing;
        var before = Settings.Reports.Count(r => r.State == FrenchReportState.Sent);
        if (FrenchReports.Apply(Settings, declarations.Value!).Count > 0)
            pass.Notices.Add(new EInvoiceNotice(RejectedTitle, ReportRejectedNotice, [], EReportingPage));
        pass.Changed |= before != Settings.Reports.Count(r => r.State == FrenchReportState.Sent);
        return true;
    }

    /// <summary>Hands each period over on the first day it can go, when the business left that on.</summary>
    private async Task<bool> HandOverReportsAsync(EInvoiceOutboxPass pass, CancellationToken cancellationToken)
    {
        if (!Settings.SendReportsAutomatically)
            return true;
        var today = DateOnly.FromDateTime(LocalNow);
        var from = FrenchReports.AutomaticFrom(Settings);
        if (today <= from)
            return true;
        foreach (var kind in FrenchReports.Kinds(Settings))
        {
            foreach (var period in FrenchReportCalendar.Between(Settings.VatRegime, kind, from, today.AddDays(-1)))
            {
                if (period.From < from || period.Opens > today || FrenchReports.Latest(Settings, period) != null)
                    continue;
                var handed = await FrenchReports.HandOverAsync(Api, context.Company, Settings, period, Now, cancellationToken);
                if (!handed.Ok)
                    return !handed.Passing;
                pass.Changed = true;
            }
        }
        return true;
    }

    /// <summary>Reminds the owner, once, of a period coming due that hasn't gone yet.</summary>
    private void Remind(EInvoiceOutboxPass pass)
    {
        var today = DateOnly.FromDateTime(LocalNow);
        var start = FrenchStatuses.SendingStart(Settings.Size);
        if (today <= start)
            return;
        foreach (var kind in FrenchReports.Kinds(Settings))
        {
            foreach (var period in FrenchReportCalendar.Between(Settings.VatRegime, kind, start, today))
            {
                var key = FrenchReports.ReminderKey(period);
                if (period.To >= today || today < period.Due.AddDays(-RemindDaysBefore) || today > period.Due
                    || FrenchReports.Latest(Settings, period) is { State: not FrenchReportState.Rejected } || Settings.RemindedPeriods.Contains(key))
                    continue;
                Settings.RemindedPeriods.Add(key);
                pass.Notices.Add(new EInvoiceNotice(ReminderTitle, kind == FrenchReportKind.Transactions ? TransactionsReminder : PaymentsReminder,
                    [Short(period.From), Short(period.To), Short(period.Due)], EReportingPage));
                pass.Changed = true;
            }
        }
    }

    private static string Short(DateOnly day) => day.ToString(DateFormats.Short, CultureInfo.CurrentCulture);

    private sealed record SentDocument(EInvoiceDocumentKind Kind, string Id, string Number, DateTime IssuedOn, EInvoiceRecord Record);

    private static IEnumerable<SentDocument> Sent(CompanyData data)
    {
        foreach (var invoice in data.Invoices)
            if (invoice.EInvoice is { Country: EInvoiceCountry.France } record)
                yield return new SentDocument(EInvoiceDocumentKind.Invoice, invoice.Id, invoice.InvoiceNumber, invoice.IssueDate, record);
        foreach (var note in CorrectionNotes.All(data))
            if (note.EInvoice is { Country: EInvoiceCountry.France } record)
                yield return new SentDocument(EInvoiceDocumentKind.CorrectionNote, note.Id, note.Number, note.Date, record);
    }

    private async Task<FrenchCall<List<FrenchPlatformEvent>>> EventsOfAsync(string invoiceId, CancellationToken cancellationToken)
    {
        var all = new List<FrenchPlatformEvent>();
        string? after = null;
        for (var page = 0; page < EventPages; page++)
        {
            var events = await Api.EventsAsync(invoiceId, after, cancellationToken);
            if (!events.Ok)
                return events.As<List<FrenchPlatformEvent>>();
            all.AddRange(events.Value!.Events);
            if (!events.Value.More || events.Value.Events.Count == 0)
                break;
            after = events.Value.Events[^1].Id;
        }
        return FrenchCall<List<FrenchPlatformEvent>>.Done(all);
    }

    private EInvoiceRouteResult Taken(FrenchInvoiceTrack track, FrenchPlatformInvoice invoice, string history)
    {
        track.PlatformInvoiceId = invoice.Id;
        track.ProcessingRule = invoice.ProcessingRule ?? track.ProcessingRule;
        Merge(track, invoice.Events, Now);
        return Still(Outcome(track), TimeSpan.FromMinutes(2), history);
    }

    private static EInvoiceRouteResult Still(EInvoiceRouteResult outcome, TimeSpan after, string history) =>
        outcome.Status == EInvoiceStatus.Sending
            ? new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, CheckAgainAfter = after, HistoryText = history }
            : outcome;

    /// <summary>Argo's tag for the file, from the document and a hash of its bytes: a lost answer finds the same file, a fixed file gets a new tag.</summary>
    private static string ExternalId(EInvoiceSubmission submission)
    {
        var hash = Convert.ToHexString(SHA256.HashData(submission.File.Content))[..16].ToLowerInvariant();
        var id = new string(submission.DocumentId.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_').ToArray());
        return $"argo-{(id.Length > 40 ? id[..40] : id)}-{hash}";
    }

    // The platform can't hold the file from before the invoice was issued or first tried, whichever came first; two days cover time zones.
    private DateTime SearchFrom(EInvoiceSubmission submission) =>
        new[] { submission.Document.IssueDate.ToDateTime(TimeOnly.MinValue), submission.Record.IssuedAt ?? Now, submission.Record.France?.SendTriedAt ?? Now, Now }
            .Min().AddDays(-2);

    private EInvoiceRouteResult? Usable(EInvoiceRecord record)
    {
        if (!HasCredentials)
            return Wait(WaitingForCredentials, "No client ID or secret for the platform.");
        if (record.Environment != Settings.Environment)
            return Wait(EnvironmentDoesNotMatch, "The platform settings are for another system than the invoice.");
        return null;
    }

    private static EInvoiceRouteResult Stop<T>(FrenchCall<T> call) => call.Outcome switch
    {
        FrenchCallOutcome.Credentials => Wait(WaitingForCredentials, $"The platform refused the credentials ({call.Status})."),
        FrenchCallOutcome.NotVerified => Wait(WaitingForVerification, $"The platform refused access ({call.Status})."),
        _ => new EInvoiceRouteResult
        {
            Status = EInvoiceStatus.WaitingToSend, TryAgain = true, HistoryText = CouldNotReach,
            Error = call.PlatformText ?? $"The platform answered {call.Status}."
        }
    };

    private static EInvoiceRouteResult Wait(string text, string error) =>
        new() { Status = EInvoiceStatus.WaitingToSend, TryAgain = true, HistoryText = text, Error = error };

    private static EInvoiceConnectionResult Failed(string summary) => new() { Ok = false, Summary = summary };

    private static string? Said(FrenchStatusEvent status) =>
        status.Reason is { } reason ? (status.Note is { } note ? $"{reason}: {note}" : reason) : status.Note;

    private IncomingEInvoice Incoming(FrenchPlatformInvoice invoice, byte[] file)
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
        var track = new FrenchInvoiceTrack { PlatformInvoiceId = invoice.Id, ProcessingRule = invoice.ProcessingRule };
        Merge(track, invoice.Events, Now);
        return new IncomingEInvoice
        {
            Country = EInvoiceCountry.France,
            Source = IncomingEInvoiceSource.TaxSystem,
            ReceivedAt = invoice.CreatedAt == DateTime.MinValue ? Now : invoice.CreatedAt,
            SupplierName = document?.Seller.Name ?? string.Empty,
            SupplierTaxId = document == null ? null : document.Seller.VatId ?? FranceModule.Siren(document.Seller),
            Number = document?.Number ?? string.Empty,
            IssueDate = document?.IssueDate.ToDateTime(TimeOnly.MinValue),
            DueDate = document?.DueDate?.ToDateTime(TimeOnly.MinValue),
            Total = document?.Totals.Payable ?? 0m,
            Currency = document?.Currency ?? "EUR",
            SystemId = invoice.Id,
            Format = document?.Source?.Format ?? EInvoiceSourceFormat.Unknown,
            Profile = document?.Specification,
            FileName = $"facture-{invoice.Id}" + (file.AsSpan().StartsWith("%PDF"u8) ? ".pdf" : ".xml"),
            File = file,
            Status = document == null ? IncomingEInvoiceStatus.NeedsALook : IncomingEInvoiceStatus.New,
            France = track
        };
    }
}
