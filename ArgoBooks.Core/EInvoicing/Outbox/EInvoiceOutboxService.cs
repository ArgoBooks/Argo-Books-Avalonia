using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Core.EInvoicing.Outbox;

/// <summary>A document whose legal limit is a day away or past.</summary>
public sealed record EInvoiceDeadlineWarning(EInvoiceDocumentKind Kind, string DocumentId, string Number, EInvoiceCountry Country, DateTime Deadline);

/// <summary>A document the tax system or the customer refused in this pass.</summary>
public sealed record EInvoiceRejection(EInvoiceDocumentKind Kind, string DocumentId, string Number, EInvoiceCountry Country, EInvoiceStatus Status);

/// <summary>Something a pass wants the owner told, such as an e-reporting period coming due; the texts are translated with their arguments.</summary>
public sealed record EInvoiceNotice(string Title, string Text, IReadOnlyList<string> Arguments, string Page);

/// <summary>What one pass of the outbox did.</summary>
public sealed class EInvoiceOutboxPass
{
    public int Sent { get; internal set; }
    public int Accepted { get; internal set; }
    public int TriedAgainLater { get; internal set; }
    public int IncomingAdded { get; internal set; }
    public List<EInvoiceRejection> Rejections { get; } = [];
    public List<EInvoiceDeadlineWarning> Warnings { get; } = [];
    public List<EInvoiceNotice> Notices { get; } = [];

    /// <summary>True when the pass changed the company's data, so it needs saving.</summary>
    public bool Changed { get; internal set; }
}

/// <summary>
/// Sends what waits in <see cref="CompanyData.EInvoiceOutbox"/>, asks for answers to what was sent,
/// fetches supplier invoices each hour and finds limits a day away. A failed send is tried again after
/// 1, 5, 15 and 60 minutes and then hourly; a rejection is never sent again by itself.
/// </summary>
public sealed class EInvoiceOutboxService(TimeProvider? clock = null, HttpClient? http = null, Action<Exception, string>? logError = null)
{
    private static readonly TimeSpan[] Backoff = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(60)];

    /// <summary>How often supplier invoices are fetched while the company is open.</summary>
    public static readonly TimeSpan FetchEvery = TimeSpan.FromHours(1);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private bool _running;

    /// <summary>How long to wait before the next try after <paramref name="attempts"/> failed ones.</summary>
    public static TimeSpan BackoffAfter(int attempts) =>
        attempts <= 0 ? TimeSpan.Zero : attempts <= Backoff.Length ? Backoff[attempts - 1] : Backoff[^1];

    /// <summary>Whether a pass is under way. A pass that starts while another runs returns at once.</summary>
    public bool IsRunning => _running;

    /// <summary>Whether the company has anything for the outbox to do: something queued, a country that fetches, or a limit to watch.</summary>
    public static bool HasWork(CompanyData? data) =>
        data != null && (data.EInvoiceOutbox is { Count: > 0 } || EInvoiceCountries.For(data) is { } country
            && data.Settings.EInvoicing?.For(country) is { Enabled: true });

    /// <summary>Runs one pass over the company's outbox. <paramref name="fetchNow"/> fetches supplier invoices whatever the hour.</summary>
    public async Task<EInvoiceOutboxPass> RunAsync(CompanyData data, bool fetchNow = false, CancellationToken cancellationToken = default)
    {
        var pass = new EInvoiceOutboxPass();
        if (_running)
            return pass;
        _running = true;
        try
        {
            foreach (var item in (data.EInvoiceOutbox ?? []).ToList())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (item.NextAttemptAt <= Now)
                    await ProcessAsync(data, item, pass, cancellationToken);
            }

            await FetchIncomingAsync(data, fetchNow, pass, cancellationToken);
            await RunBackgroundWorkAsync(data, fetchNow, pass, cancellationToken);
            WarnOfDeadlines(data, pass);
            if (pass.Changed)
                data.MarkAsModified();
            return pass;
        }
        finally
        {
            _running = false;
        }
    }

    private DateTime Now => _clock.GetUtcNow().UtcDateTime;

    private async Task ProcessAsync(CompanyData data, EInvoiceOutboxItem item, EInvoiceOutboxPass pass, CancellationToken cancellationToken)
    {
        var (invoice, note) = Find(data, item);
        var expense = item.DocumentKind == EInvoiceDocumentKind.SelfInvoice ? data.Expenses.FirstOrDefault(e => e.Id == item.DocumentId) : null;
        var payment = item.DocumentKind == EInvoiceDocumentKind.PaymentComplement ? data.Payments.FirstOrDefault(p => p.Id == item.DocumentId) : null;
        var record = expense?.SelfInvoice?.Record ?? note?.EInvoice ?? payment?.EInvoice
                     ?? (item.DocumentKind == EInvoiceDocumentKind.Invoice ? invoice?.EInvoice : null);
        if ((invoice == null && expense?.SelfInvoice == null) || record == null
            || (item.Action != EInvoiceOutboxAction.FollowUp && EInvoiceResults.IsFinal(record.Status))
            || record.Status is EInvoiceStatus.Exported || record.AwaitsOwner)
        {
            Remove(data, item, pass);
            return;
        }

        var route = EInvoiceModules.For(item.Country)?.CreateRoute(EInvoiceRouteContext.For(data, item.Country, http, _clock));
        if (route == null || record.File == null)
        {
            Later(item, "No route can send this document with the current settings.", pass);
            return;
        }

        var submission = new EInvoiceSubmission
        {
            Kind = item.DocumentKind,
            DocumentId = item.DocumentId,
            Record = record,
            Document = expense != null ? EInvoiceIssuer.SelfInvoiceDocumentFor(data, expense) : EInvoiceIssuer.DocumentFor(data, item.Country, invoice!, note),
            File = new EInvoiceFile { Content = record.File, FileName = record.FileName ?? string.Empty, Format = record.Format }
        };

        if (item.Action == EInvoiceOutboxAction.Send)
            record.Status = EInvoiceStatus.Sending;

        EInvoiceRouteResult result;
        try
        {
            result = item.Action switch
            {
                EInvoiceOutboxAction.Send => await route.SendAsync(submission, cancellationToken),
                EInvoiceOutboxAction.Poll => await route.PollAsync(submission, cancellationToken),
                _ => await route.FollowUpAsync(submission, item.FollowUp ?? string.Empty, cancellationToken)
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logError?.Invoke(ex, $"E-invoice {item.Action} for {item.DocumentId}");
            result = EInvoiceRouteResult.Retry(ex.Message);
        }

        pass.Changed = true;
        var now = Now;
        var issuedOn = expense?.SelfInvoice!.IssueDate ?? note?.Date ?? invoice!.IssueDate;
        if (record.AwaitsOwner)
        {
            EInvoiceResults.Apply(record, result, now, issuedOn);
            Remove(data, item, pass);
            return;
        }
        if (result.TryAgain || (result.Status == EInvoiceStatus.WaitingToSend && item.Action != EInvoiceOutboxAction.FollowUp))
        {
            item.Attempts++;
            item.LastError = result.Error;
            item.NextAttemptAt = now + BackoffAfter(item.Attempts);
            EInvoiceResults.ApplyRetry(record, result, now, item.NextAttemptAt);
            pass.TriedAgainLater++;
            return;
        }

        if (item.Action == EInvoiceOutboxAction.FollowUp)
        {
            // A follow-up that watches a delivered document can end it as refused by the customer, as Slovakia's Peppol buyers can.
            if (result.Status == EInvoiceStatus.RejectedByCustomer && record.Status != EInvoiceStatus.RejectedByCustomer)
            {
                EInvoiceResults.Apply(record, result, now, issuedOn);
                pass.Rejections.Add(new EInvoiceRejection(item.DocumentKind, item.DocumentId, expense?.SelfInvoice!.Number ?? note?.Number ?? invoice!.InvoiceNumber,
                    item.Country, result.Status));
                Remove(data, item, pass);
                return;
            }
            if (result.HistoryText != null)
                record.Log(now, result.HistoryText);
            if (result.CheckAgainAfter is { } later)
            {
                item.Attempts = 0;
                item.LastError = null;
                item.NextAttemptAt = now + later;
                return;
            }
            Remove(data, item, pass);
            return;
        }

        EInvoiceResults.Apply(record, result, now, issuedOn);
        if (item.Action == EInvoiceOutboxAction.Send)
            pass.Sent++;

        if (result.Status == EInvoiceStatus.Sending)
        {
            item.Action = EInvoiceOutboxAction.Poll;
            item.Attempts = 0;
            item.LastError = null;
            item.NextAttemptAt = now + (result.CheckAgainAfter ?? Backoff[0]);
            return;
        }

        Remove(data, item, pass);
        if (result.Status is EInvoiceStatus.Accepted or EInvoiceStatus.AcceptedNotDelivered)
        {
            pass.Accepted++;
            data.Settings.EInvoicing?.Ensure(item.Country).LastAcceptedAt = now;
            foreach (var followUp in result.FollowUps)
            {
                data.EInvoiceOutbox!.Add(new EInvoiceOutboxItem
                {
                    DocumentKind = item.DocumentKind, DocumentId = item.DocumentId, Country = item.Country, Action = EInvoiceOutboxAction.FollowUp,
                    FollowUp = followUp, CreatedAt = now, NextAttemptAt = now
                });
            }
        }
        else if (result.Status is EInvoiceStatus.Rejected or EInvoiceStatus.RejectedByCustomer)
        {
            pass.Rejections.Add(new EInvoiceRejection(item.DocumentKind, item.DocumentId, expense?.SelfInvoice!.Number ?? note?.Number ?? invoice!.InvoiceNumber,
                item.Country, result.Status));
        }
    }

    private static (Invoice? Invoice, CorrectionNote? Note) Find(CompanyData data, EInvoiceOutboxItem item)
    {
        if (item.DocumentKind == EInvoiceDocumentKind.Invoice)
            return (data.Invoices.FirstOrDefault(i => i.Id == item.DocumentId), null);
        if (item.DocumentKind == EInvoiceDocumentKind.SelfInvoice)
            return (null, null);
        // A payment complement's invoice is the invoice its payment pays.
        if (item.DocumentKind == EInvoiceDocumentKind.PaymentComplement)
            return (data.Payments.FirstOrDefault(p => p.Id == item.DocumentId) is { } payment ? data.GetInvoice(payment.InvoiceId) : null, null);
        var note = CorrectionNotes.All(data).FirstOrDefault(n => n.Id == item.DocumentId);
        return (note == null ? null : data.Invoices.FirstOrDefault(i => i.Id == note.InvoiceId), note);
    }

    private void Later(EInvoiceOutboxItem item, string error, EInvoiceOutboxPass pass)
    {
        item.LastError = error;
        item.NextAttemptAt = Now + Backoff[^1];
        pass.Changed = true;
    }

    private static void Remove(CompanyData data, EInvoiceOutboxItem item, EInvoiceOutboxPass pass)
    {
        if (data.EInvoiceOutbox?.Remove(item) == true)
            pass.Changed = true;
    }

    private async Task FetchIncomingAsync(CompanyData data, bool fetchNow, EInvoiceOutboxPass pass, CancellationToken cancellationToken)
    {
        if (EInvoiceCountries.For(data) is not { } country
            || data.Settings.EInvoicing?.For(country) is not { Enabled: true, FetchIncoming: true } settings)
            return;

        var now = Now;
        if (!fetchNow && settings.LastFetchedAt is { } last && now - last < FetchEvery)
            return;
        if (EInvoiceModules.For(country)?.CreateRoute(EInvoiceRouteContext.For(data, country, http, _clock)) is not { } route)
            return;

        IReadOnlyList<IncomingEInvoice> fetched;
        try
        {
            fetched = await route.FetchIncomingAsync(settings.LastFetchedAt ?? settings.StartDate ?? now.AddDays(-30), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logError?.Invoke(ex, $"Fetching incoming e-invoices for {country}");
            return;
        }

        var incoming = data.IncomingEInvoices ??= [];
        foreach (var invoice in fetched)
        {
            invoice.Country ??= country;
            var known = incoming.Any(i => i.SystemId != null ? i.SystemId == invoice.SystemId && i.Country == invoice.Country && i.Part == invoice.Part
                : i.SystemId == null && i.Number == invoice.Number && i.SupplierTaxId == invoice.SupplierTaxId);
            if (known)
                continue;
            incoming.Add(invoice);
            pass.IncomingAdded++;
        }
        settings.LastFetchedAt = now;
        pass.Changed = true;
    }

    private async Task RunBackgroundWorkAsync(CompanyData data, bool now, EInvoiceOutboxPass pass, CancellationToken cancellationToken)
    {
        if (EInvoiceCountries.For(data) is not { } country || data.Settings.EInvoicing?.For(country) is not { Enabled: true }
            || EInvoiceModules.For(country)?.CreateRoute(EInvoiceRouteContext.For(data, country, http, _clock)) is not IEInvoiceBackgroundWork work)
            return;
        try
        {
            await work.RunAsync(pass, now, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logError?.Invoke(ex, $"E-invoicing background work for {country}");
        }
    }

    private void WarnOfDeadlines(CompanyData data, EInvoiceOutboxPass pass)
    {
        var now = Now;
        foreach (var invoice in data.Invoices)
        {
            if (invoice.EInvoice is { } record && EInvoiceDeadlines.WarningDue(record, now))
                Warn(pass, record, EInvoiceDocumentKind.Invoice, invoice.Id, invoice.InvoiceNumber);
        }
        foreach (var note in CorrectionNotes.All(data))
        {
            if (note.EInvoice is { } record && EInvoiceDeadlines.WarningDue(record, now))
                Warn(pass, record, EInvoiceDocumentKind.CorrectionNote, note.Id, note.Number);
        }
        foreach (var expense in data.Expenses)
        {
            if (expense.SelfInvoice is { Record: { } record } self && EInvoiceDeadlines.WarningDue(record, now))
                Warn(pass, record, EInvoiceDocumentKind.SelfInvoice, expense.Id, self.Number);
        }
        foreach (var payment in data.Payments)
        {
            if (payment.EInvoice is { } record && EInvoiceDeadlines.WarningDue(record, now))
                Warn(pass, record, EInvoiceDocumentKind.PaymentComplement, payment.Id, data.GetInvoice(payment.InvoiceId)?.InvoiceNumber ?? payment.Id);
        }
    }

    private static void Warn(EInvoiceOutboxPass pass, EInvoiceRecord record, EInvoiceDocumentKind kind, string id, string number)
    {
        record.DeadlineWarnedFor = record.Deadline;
        pass.Warnings.Add(new EInvoiceDeadlineWarning(kind, id, number, record.Country, record.Deadline!.Value));
        pass.Changed = true;
    }
}
