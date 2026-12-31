using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>How asking the SAT to cancel a payment complement ended.</summary>
public enum ComplementCancelOutcome
{
    Cancelled,

    /// <summary>The SAT asks the customer to accept the cancellation in its portal first.</summary>
    WaitingForCustomer,

    Refused,
    Unreachable
}

/// <summary>What a cancellation of a payment complement came to, with Facturapi's own words when it refused.</summary>
public sealed record ComplementCancelResult(ComplementCancelOutcome Outcome, string? Message = null);

/// <summary>A payment's complement as it stood, so undo can put the records and the outbox back as they were.</summary>
public sealed class ComplementSnapshot
{
    private readonly List<(Payment Part, EInvoiceRecord? Record)> _records;
    private readonly List<EInvoiceOutboxItem> _items;

    internal ComplementSnapshot(List<(Payment, EInvoiceRecord?)> records, List<EInvoiceOutboxItem> items)
    {
        _records = records;
        _items = items;
    }

    public void Restore(CompanyData data)
    {
        var ids = _records.Select(r => r.Part.Id).ToHashSet();
        foreach (var (part, record) in _records)
            part.EInvoice = record;
        data.EInvoiceOutbox?.RemoveAll(i => i.DocumentKind == EInvoiceDocumentKind.PaymentComplement && ids.Contains(i.DocumentId));
        if (_items.Count > 0)
            (data.EInvoiceOutbox ??= []).AddRange(_items);
    }
}

/// <summary>The payment complement (CFDI de pago) a payment on a stamped PPD invoice needs: one per payment, however many invoices it pays.</summary>
public static class MexicoComplements
{
    /// <summary>The motive a payment complement is cancelled with when its payment is deleted: issued with errors, with nothing replacing it.</summary>
    public const string CancelMotive = "02";

    // The problem texts are constants because the windows translate them when they show them, and the translation tool reads constants.
    public const string NoStampedXmlMeaning = "Argo doesn't have the stamped XML of the invoice this payment pays, which the payment complement takes the customer and taxes from.";
    public const string NoStampedXmlStep = "Open the invoice's e-invoice details and check that it shows as stamped, then save the payment again.";
    public const string MoreThanOwedMeaning = "This payment is more than the invoice still owed, and the SAT only takes a payment complement for up to what was owed.";
    public const string MoreThanOwedStep = "Lower the amount to what the invoice still owes, then save the payment.";
    public const string NoRateMeaning = "Argo doesn't have the exchange rate for the payment date, which a payment complement in a currency other than MXN needs.";
    public const string NoRateStep = "Connect to the internet so Argo can fetch the day's rate, then save the payment again.";
    public const string NoKeyMeaning = "There's no Facturapi key to stamp the payment complement with.";
    public const string NoKeyStep = "Add the organization's Facturapi key in Settings, E-invoicing, then save the payment again.";
    public const string ReceiverMeaning = "The SAT's register doesn't match the customer's name, RFC, régimen or postal code.";
    public const string ReceiverStep = "Check the customer's details against their Constancia de Situación Fiscal, then save the payment again.";
    public const string RefusedMeaning = "Facturapi or the SAT refused the payment complement.";
    public const string RefusedStep = "Fix what the message names, then save the payment again.";
    public const string FailedMeaning = "Facturapi couldn't stamp the payment complement with the SAT after trying for a while.";
    public const string CancelledElsewhereMeaning = "The payment complement was cancelled in Facturapi.";
    public const string SaveAgainStep = "Save the payment again to stamp a new payment complement.";
    public const string NotWithFacturapi = "Facturapi has no record of this payment complement.";
    public const string NotCancelled = "The SAT didn't cancel the payment complement.";

    /// <summary>The stamped invoice paid later that a payment towards <paramref name="invoiceId"/> needs a complement for, or null.</summary>
    public static Invoice? InvoiceNeedingComplement(CompanyData data, string? invoiceId) =>
        EInvoiceCountries.For(data) == EInvoiceCountry.Mexico
        && data.Settings.EInvoicing?.For(EInvoiceCountry.Mexico) is { Enabled: true }
        && !string.IsNullOrEmpty(invoiceId)
        && data.GetInvoice(invoiceId) is { EInvoice: { Country: EInvoiceCountry.Mexico, Status: EInvoiceStatus.Accepted or EInvoiceStatus.AcceptedNotDelivered, Ids.Uuid.Length: > 0 } record } invoice
        && invoice.EInvoiceDetails?.MexicoMetodoPago == SatCatalogs.PaidLater
        && !IsCancelled(record)
            ? invoice
            : null;

    /// <summary>Whether the payment is money received on a stamped invoice paid later, which a complement has to cover.</summary>
    public static bool Covers(CompanyData data, Payment payment) =>
        !payment.IsRefund && payment.Amount > 0m && InvoiceNeedingComplement(data, payment.InvoiceId) != null;

    /// <summary>Whether the SAT has cancelled the CFDI a record holds.</summary>
    public static bool IsCancelled(EInvoiceRecord record) => record.History.Any(h => h.Text == FacturapiMessages.Cancelled);

    /// <summary>The part of the payment that holds its complement's record: the one that has it, else the one the payment is named after.</summary>
    public static Payment HolderOf(CompanyData data, Payment payment)
    {
        if (payment.GroupId == null)
            return payment;
        var parts = PaymentGroups.Parts(data, payment.GroupId);
        return parts.FirstOrDefault(p => p.EInvoice != null) ?? parts.FirstOrDefault(p => p.Id == payment.GroupId) ?? parts.FirstOrDefault() ?? payment;
    }

    /// <summary>The record of the complement that covers the payment a part belongs to.</summary>
    public static EInvoiceRecord? RecordFor(CompanyData data, Payment payment) => HolderOf(data, payment).EInvoice;

    /// <summary>True when the payment's complement is with the SAT or stamped, so the payment can't change without cancelling it.</summary>
    public static bool HasGone(IEnumerable<Payment> parts) => parts.Any(p => p.EInvoice?.IsLocked == true);

    /// <summary>The payments whose complements pay the invoice and still stand, which stop the SAT cancelling the invoice.</summary>
    public static IEnumerable<Payment> StandingOn(CompanyData data, Invoice invoice) =>
        invoice.EInvoice?.Ids.Uuid is not { Length: > 0 } uuid
            ? []
            : data.Payments.Where(p => p.EInvoice is { Status: EInvoiceStatus.WaitingToSend or EInvoiceStatus.Sending or EInvoiceStatus.Accepted or EInvoiceStatus.AcceptedNotDelivered } record
                                       && !IsCancelled(record)
                                       && CfdiComplement.UuidsIn(record.File).Contains(uuid, StringComparer.OrdinalIgnoreCase));

    /// <summary>The c_FormaPago code for how a payment method moves money; a payment through a processor is paid through an intermediary (31).</summary>
    public static string FormFor(PaymentMethod method) => method switch
    {
        PaymentMethod.Cash => "01",
        PaymentMethod.Check => "02",
        PaymentMethod.BankTransfer => "03",
        PaymentMethod.CreditCard => "04",
        PaymentMethod.DebitCard => "28",
        _ => "31"
    };

    /// <summary>The instalment the payment is on the invoice and what was owed before it; a complement written before keeps its place in the chain.</summary>
    public static (int Installment, decimal OwedBefore) Figures(CompanyData data, Invoice invoice, IReadOnlyCollection<Payment> parts)
    {
        var uuid = invoice.EInvoice?.Ids.Uuid ?? string.Empty;
        var previous = parts.Select(p => p.EInvoice).FirstOrDefault(r => r is { File: not null } && r.Status != EInvoiceStatus.NotNeeded);
        if (uuid.Length > 0 && CfdiComplement.PlaceIn(previous?.File, uuid) is { } place)
            return place;

        var own = parts.Select(p => p.Id).ToHashSet();
        var others = data.Payments.Where(p => p.InvoiceId == invoice.Id && !own.Contains(p.Id) && !p.IsRefund && p.Amount > 0m).ToList();
        var highest = uuid.Length == 0 ? 0 : others
            .Select(p => RecordFor(data, p))
            .Where(r => r is { File: not null } && r.Status != EInvoiceStatus.NotNeeded)
            .Select(r => CfdiComplement.PlaceIn(r!.File, uuid)?.Installment ?? 0)
            .DefaultIfEmpty(0)
            .Max();
        var owed = Math.Round(InvoiceTotalsService.Owes(invoice, data.Payments, own), Places(invoice.OriginalCurrency), MidpointRounding.AwayFromZero);
        return (Math.Max(others.Count, highest) + 1, owed);
    }

    /// <summary>Writes and queues the complement for the whole payment a part belongs to, or returns null when no part needs one.</summary>
    public static EInvoiceRecord? Issue(CompanyData data, Payment payment, decimal? exchange = null)
    {
        var recordId = PaymentGroups.RecordIdOf(payment);
        var parts = PaymentGroups.Parts(data, recordId);
        if (parts.Count == 0)
            parts = [payment];
        var previous = parts.Select(p => p.EInvoice).FirstOrDefault(r => r != null);
        if (previous is { IsLocked: true })
            return previous;

        var holder = parts.FirstOrDefault(p => p.EInvoice != null) ?? parts.FirstOrDefault(p => p.Id == recordId) ?? parts[0];
        var now = EInvoiceIssuer.Clock.GetUtcNow().UtcDateTime;
        var partIds = parts.Select(p => p.Id).ToHashSet();
        var paid = parts.Where(p => !p.IsRefund && p.Amount > 0m)
            .Select(p => (Part: p, Invoice: InvoiceNeedingComplement(data, p.InvoiceId)))
            .Where(x => x.Invoice != null)
            .ToList();

        if (paid.Count == 0)
        {
            data.EInvoiceOutbox?.RemoveAll(i => i.DocumentKind == EInvoiceDocumentKind.PaymentComplement && partIds.Contains(i.DocumentId));
            if (previous is { Status: not EInvoiceStatus.NotNeeded })
            {
                previous.Status = EInvoiceStatus.NotNeeded;
                previous.Deadline = null;
                previous.Log(now, EInvoiceResults.Withdrawn);
            }
            return null;
        }

        var settings = data.Settings.EInvoicing!.Ensure(EInvoiceCountry.Mexico);
        var record = new EInvoiceRecord
        {
            Country = EInvoiceCountry.Mexico,
            Format = EInvoiceFormat.Cfdi40,
            Route = EInvoiceIssuer.RouteKindFor(EInvoiceCountry.Mexico, settings),
            Environment = settings.Environment,
            IssuedAt = now,
            FileCount = previous?.FileCount ?? 0,
            History = [.. previous?.History ?? []]
        };

        var localNow = Local(now);
        var paidAt = PaidAt(holder.Date, localNow);
        record.Deadline = SatCatalogs.PaymentComplementDue(paidAt.Date).AddDays(1).AddTicks(-1);

        var problems = new List<EInvoiceProblem>();
        var documents = new List<CfdiPaidDocument>();
        CfdiStampedReceiver? receiver = null;
        foreach (var (part, invoice) in paid)
        {
            if (CfdiComplement.ReadStamped(invoice!.EInvoice!) is not { } stamped)
            {
                problems.Add(Problem(EInvoiceProblemSource.Check, "ARGO-MX-PAGO-XML", NoStampedXmlMeaning, NoStampedXmlStep, EInvoiceFieldTarget.Invoice));
                continue;
            }
            receiver ??= ReceiverFor(data, invoice, stamped.Receiver);
            var places = Places(stamped.Currency);
            var (installment, before) = Figures(data, invoice, parts);
            var amount = Math.Round(part.Amount, places, MidpointRounding.AwayFromZero);
            if (before <= 0m || amount > before)
                problems.Add(Problem(EInvoiceProblemSource.Check, "ARGO-MX-PAGO-SALDO", MoreThanOwedMeaning, MoreThanOwedStep, EInvoiceFieldTarget.Invoice));
            documents.Add(new CfdiPaidDocument(invoice.EInvoice!.Ids.Uuid!, stamped.Currency, installment, before, amount, CfdiComplement.Prorate(stamped, amount)));
        }

        var currency = documents.FirstOrDefault()?.Currency ?? "MXN";
        decimal? rate = null;
        if (documents.Count > 0 && !string.Equals(currency, "MXN", StringComparison.OrdinalIgnoreCase))
        {
            rate = exchange ?? ExchangeRateService.Instance?.GetExchangeRate(currency, "MXN", paidAt.Date);
            if (rate is not > 0m)
                problems.Add(Problem(EInvoiceProblemSource.Check, "ARGO-MX-PAGO-TIPOCAMBIO", NoRateMeaning, NoRateStep, EInvoiceFieldTarget.Invoice));
        }

        foreach (var part in parts.Where(p => p != holder))
            part.EInvoice = null;
        data.EInvoiceOutbox?.RemoveAll(i => i.DocumentKind == EInvoiceDocumentKind.PaymentComplement && partIds.Contains(i.DocumentId));
        holder.EInvoice = record;

        if (problems.Count > 0)
        {
            record.Status = EInvoiceStatus.Rejected;
            record.Problems = problems;
            record.Log(now, EInvoiceResults.StoppedByChecks, EInvoiceHistoryState.Failed);
            return record;
        }

        // A key Facturapi never made a CFDI for can go again; one that ended in a failed CFDI can't, so that one gets a new key.
        var key = previous is { Ids.FacturapiId: null } && CfdiComplement.KeyOf(previous.File) is { } kept ? kept : Guid.NewGuid().ToString("N");
        var file = CfdiComplement.Write(new CfdiComplementRequest
        {
            Receiver = receiver!,
            PaymentForm = holder.MexicoPaymentForm is { Length: > 0 } form && form != SatCatalogs.NotYetKnown ? form : FormFor(holder.PaymentMethod),
            PaidAt = paidAt,
            Currency = currency,
            Exchange = rate is { } found ? Math.Round(found, 6, MidpointRounding.AwayFromZero) : null,
            OperationNumber = OperationNumber(holder.ReferenceNumber),
            Documents = documents,
            Key = key
        });

        record.FileCount++;
        record.File = file;
        record.FileName = holder.Id + "-pago.json";
        record.Status = EInvoiceStatus.WaitingToSend;
        if (previous?.Status != EInvoiceStatus.WaitingToSend)
            record.Log(now, previous?.Status == EInvoiceStatus.Rejected ? EInvoiceResults.SentAgain : EInvoiceResults.Issued, EInvoiceHistoryState.Waiting);

        EInvoiceIssuer.Queue(data, EInvoiceDocumentKind.PaymentComplement, holder.Id, record, now);
        // The SAT takes no payment dated in the future, so a payment recorded ahead waits in the outbox for its day.
        if (paidAt > localNow)
            data.EInvoiceOutbox![^1].NextAttemptAt = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(paidAt, DateTimeKind.Unspecified), TimeZoneInfo.Local);
        return record;
    }

    /// <summary>What the payment's complement looks like now, for undo to put back.</summary>
    public static ComplementSnapshot Snapshot(CompanyData data, IEnumerable<Payment> parts)
    {
        var list = parts.Distinct().ToList();
        var ids = list.Select(p => p.Id).ToHashSet();
        return new ComplementSnapshot(
            [.. list.Select(p => (p, p.EInvoice))],
            data.EInvoiceOutbox?.Where(i => i.DocumentKind == EInvoiceDocumentKind.PaymentComplement && ids.Contains(i.DocumentId)).ToList() ?? []);
    }

    /// <summary>Takes the payment's complement out of the outbox, as deleting a payment whose complement hasn't gone does.</summary>
    public static void Withdraw(CompanyData data, IEnumerable<Payment> parts)
    {
        var ids = parts.Select(p => p.Id).ToHashSet();
        data.EInvoiceOutbox?.RemoveAll(i => i.DocumentKind == EInvoiceDocumentKind.PaymentComplement && ids.Contains(i.DocumentId));
    }

    /// <summary>Cancels the payment's stamped complement with the SAT through Facturapi, motive 02, and notes the answer on its record.</summary>
    public static async Task<ComplementCancelResult> CancelAsync(CompanyData data, Payment payment, HttpClient? http = null, CancellationToken cancellationToken = default)
    {
        if (RecordFor(data, payment) is not { Status: EInvoiceStatus.Accepted or EInvoiceStatus.AcceptedNotDelivered } record)
            return new ComplementCancelResult(ComplementCancelOutcome.Refused, NotWithFacturapi);
        if (IsCancelled(record))
            return new ComplementCancelResult(ComplementCancelOutcome.Cancelled);

        var route = new FacturapiRoute(EInvoiceRouteContext.For(data, EInvoiceCountry.Mexico, http, EInvoiceIssuer.Clock));
        var result = await route.CancelComplementAsync(record, cancellationToken);
        var now = EInvoiceIssuer.Clock.GetUtcNow().UtcDateTime;
        if (result.Outcome == ComplementCancelOutcome.Cancelled)
        {
            record.Log(now, FacturapiMessages.Cancelled);
            record.Deadline = null;
        }
        else if (result.Outcome == ComplementCancelOutcome.WaitingForCustomer && record.History.LastOrDefault()?.Text != FacturapiMessages.WaitingForAcceptance)
        {
            record.Log(now, FacturapiMessages.CancelRequested);
            record.Log(now, FacturapiMessages.WaitingForAcceptance, EInvoiceHistoryState.Waiting);
        }
        return result;
    }

    internal static EInvoiceProblem Problem(EInvoiceProblemSource source, string code, string meaning, string step, EInvoiceFieldTarget? target = null,
        string? systemText = null) => new()
    {
        Source = source,
        Code = code,
        SystemText = systemText,
        Meaning = meaning,
        WhatToDo = [step],
        Field = target is { } field ? new EInvoiceFieldRef { Target = field } : null
    };

    // The stamped invoice names the receiver as the SAT had it then; the customer's régimen and postal code as kept now win, since those are what the owner fixes after a refusal.
    private static CfdiStampedReceiver ReceiverFor(CompanyData data, Invoice invoice, CfdiStampedReceiver stamped)
    {
        var customer = data.GetCustomer(invoice.CustomerId);
        if (!string.Equals(customer?.TaxNumber?.Trim(), stamped.TaxId, StringComparison.OrdinalIgnoreCase))
            return stamped;
        var details = customer!.EInvoicing;
        return stamped with
        {
            TaxSystem = details?.MexicoRegimenFiscal is { Length: > 0 } regimen ? regimen.Trim() : stamped.TaxSystem,
            Zip = details?.MexicoPostalCode is { Length: > 0 } zip ? zip.Trim() : stamped.Zip
        };
    }

    // FechaPago is when the money arrived; a payment recorded without a time goes at noon, as the SAT's filling guide says, but never later than now.
    private static DateTime PaidAt(DateTime date, DateTime localNow)
    {
        var at = date.TimeOfDay == TimeSpan.Zero ? date.Date.AddHours(12) : date;
        at = new DateTime(at.Ticks - at.Ticks % TimeSpan.TicksPerSecond);
        var now = new DateTime(localNow.Ticks - localNow.Ticks % TimeSpan.TicksPerSecond);
        return at > now && at.Date == now.Date ? now : at;
    }

    private static DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZoneInfo.Local);

    // NumOperacion holds 1 to 100 characters and no vertical bar.
    private static string? OperationNumber(string? reference)
    {
        var text = reference?.Replace("|", string.Empty).Trim();
        return string.IsNullOrEmpty(text) ? null : text.Length > 100 ? text[..100] : text;
    }

    private static int Places(string? currency) => CurrencyInfo.GetByCode(string.IsNullOrEmpty(currency) ? "MXN" : currency).DecimalPlaces;
}
