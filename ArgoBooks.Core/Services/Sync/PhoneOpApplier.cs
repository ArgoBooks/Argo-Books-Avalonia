using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Mileage;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Core.Services.Sync;

/// <summary>An item from the server's queue as it was pulled.</summary>
public sealed record PulledPhoneItem(long ServerId, string Ciphertext);

/// <summary>What became of one item from the phone.</summary>
public enum PhoneItemOutcome
{
    Booked,
    Rejected,
    Held,

    /// <summary>Already in the books or already held, so nothing new was added.</summary>
    Duplicate,

    /// <summary>Booked or checked, and waiting to be emailed once the books holding it are saved.</summary>
    AwaitingSend
}

/// <summary>A queue item opened as far as it goes, ready to book on the thread that owns the company.</summary>
public sealed class OpenedPhoneItem
{
    public long ServerId { get; init; }

    public string Ciphertext { get; init; } = string.Empty;

    /// <summary>The held entry this item was opened from, when it is a retry.</summary>
    public HeldPhoneItem? Held { get; init; }

    public PhoneOp? Op { get; init; }

    /// <summary>The op's data read as its kind's payload class.</summary>
    public object? Payload { get; init; }

    /// <summary>A capture from a phone app that sends sync v1.</summary>
    public CapturedTransaction? Capture { get; init; }

    /// <summary>The op id or the capture's scan id; for an item that didn't open, the id its label claims.</summary>
    public string? OpId { get; init; }

    /// <summary>One of <see cref="PhoneOpCodes"/> when the item can't be booked as it is.</summary>
    public string? FailureCode { get; init; }

    public string? FailureMessage { get; init; }

    /// <summary>The op kind, <see cref="PhoneOpApplier.CaptureKind"/> for a v1 receipt or trip.add for a v1 trip.</summary>
    public string? Kind => Op?.Kind ?? (Capture == null ? null : Capture.Trip != null ? PhoneOpKinds.TripAdd : PhoneOpApplier.CaptureKind);
}

/// <summary>One item's outcome in a run.</summary>
public sealed class AppliedPhoneItem
{
    public long ServerId { get; init; }

    /// <summary>Whether the item came from the held list rather than the server's queue.</summary>
    public bool IsRetry { get; init; }

    public string? OpId { get; init; }

    public string? Kind { get; init; }

    public PhoneItemOutcome Outcome { get; internal set; }

    public PhoneOpResult? Result { get; internal set; }

    /// <summary>Whether this is the queue row of an item the file still holds.</summary>
    public bool OfHeldItem { get; internal set; }

    /// <summary>Whether the server's copy may be deleted once the books holding the outcome are saved; a held item stays there until it is settled.</summary>
    public bool CanAcknowledge => !OfHeldItem && Outcome is not (PhoneItemOutcome.Held or PhoneItemOutcome.AwaitingSend);
}

/// <summary>An invoice email the phone asked for, sent only after the save that holds the invoice.</summary>
public sealed class PendingPhoneSend
{
    internal PendingPhoneSend(AppliedPhoneItem item, OpenedPhoneItem source, string invoiceId, string? sendTo, string? message,
        bool reminder, PhoneOpResult? booking)
    {
        Item = item;
        Source = source;
        InvoiceId = invoiceId;
        SendTo = sendTo;
        Message = message;
        Reminder = reminder;
        Booking = booking;
    }

    public AppliedPhoneItem Item { get; }

    internal OpenedPhoneItem Source { get; }

    public string InvoiceId { get; }

    public string? SendTo { get; }

    public string? Message { get; }

    public bool Reminder { get; }

    /// <summary>The phone op that asked for the email.</summary>
    public string? OpId => Source.OpId;

    /// <summary>Names the send so the website emails it once; an edited op keeps the name of the first op in its chain, whose email may already have gone.</summary>
    public string? EmailKey => Source.Op?.Replaces?.FirstOrDefault(id => !string.IsNullOrWhiteSpace(id)) ?? OpId;

    /// <summary>What creating the invoice gave, for an invoice.create that also sends.</summary>
    internal PhoneOpResult? Booking { get; }
}

/// <summary>What one pass over the phone's items did to the company.</summary>
public sealed class PhoneApplyBatch
{
    public List<AppliedPhoneItem> Items { get; } = [];

    public List<PendingPhoneSend> Sends { get; } = [];

    /// <summary>Invoices whose payments changed, for the payment portal to hear about.</summary>
    public HashSet<string> TouchedInvoiceIds { get; } = [];

    /// <summary>Faults met while booking, for the error log; each one left its item held.</summary>
    public List<Exception> Errors { get; } = [];

    /// <summary>Whether the company changed, so it needs saving before anything is acknowledged.</summary>
    public bool Changed { get; internal set; }
}

/// <summary>Books what the phone sends into the company the way the desktop's own forms book it, one op at a time, each one whole or not at all.</summary>
public sealed class PhoneOpApplier
{
    /// <summary>The kind given to a receipt from a phone that sends sync v1.</summary>
    public const string CaptureKind = "capture";

    public const string NewerVersionMessage = "It came from a newer version of the phone app. Update Argo Books on this computer to add it.";
    public const string ErrorMessage = "Argo Books couldn't add it because of a problem on this computer. It's kept here and tried again.";
    public const string DiscardedMessage = "Discarded on your computer.";

    private const string ReceiptSource = "Mobile";

    private static readonly JsonSerializerOptions StrictOptions = CreateStrictOptions();
    private static readonly JsonSerializerOptions CaptureOptions = CreateCaptureOptions();

    private readonly CompanyData _data;
    private readonly IPhoneInvoiceHandler _invoices;
    private readonly SalesTaxRulesService? _rules;
    private readonly Func<string, DateTime, decimal?> _rateFor;
    private readonly Func<DateTime> _utcNow;

    public PhoneOpApplier(CompanyData data, IPhoneInvoiceHandler invoices, SalesTaxRulesService? rules = null,
        Func<string, DateTime, decimal?>? rateFor = null, Func<DateTime>? utcNow = null)
    {
        _data = data;
        _invoices = invoices;
        _rules = rules;
        _rateFor = rateFor ?? ((currency, date) => UsdConversion.CachedRate(currency, date));
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    #region Opening

    /// <summary>Opens a pulled item; safe off the UI thread, since it reads nothing of the company.</summary>
    public static OpenedPhoneItem Open(PulledPhoneItem item, string syncKeyBase64, string companyUid) =>
        OpenText(item.ServerId, item.Ciphertext, null, syncKeyBase64, companyUid);

    /// <summary>Opens a held item again, as an update may now read it.</summary>
    public static OpenedPhoneItem Reopen(HeldPhoneItem held, string syncKeyBase64, string companyUid) =>
        OpenText(held.ServerId, held.Ciphertext, held, syncKeyBase64, companyUid);

    private static OpenedPhoneItem OpenText(long serverId, string text, HeldPhoneItem? held, string syncKeyBase64, string companyUid)
    {
        var claimedId = NullIfBlank(SyncEnvelope.PeekHeader(text)?.Id);

        OpenedPhoneItem Fail(string code, string message, string? opId = null, PhoneOp? op = null) => new()
        {
            ServerId = serverId,
            Ciphertext = text,
            Held = held,
            Op = op,
            OpId = opId ?? claimedId ?? held?.OpId,
            FailureCode = code,
            FailureMessage = message
        };

        byte[] plain;
        try
        {
            plain = SyncEnvelope.Open(text, syncKeyBase64, new EnvelopeExpectation(EnvelopeKinds.Op, companyUid));
        }
        catch (EnvelopeException ex)
        {
            return Fail(PhoneOpCodes.DecryptFailed, DecryptMessage(ex.Code));
        }
        catch (ArgumentException)
        {
            return Fail(PhoneOpCodes.DecryptFailed, DecryptMessage(EnvelopeException.KeyMismatch));
        }

        bool hasKind;
        try
        {
            using var doc = JsonDocument.Parse(plain);
            hasKind = doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("kind", out _);
        }
        catch (JsonException)
        {
            return Fail(PhoneOpCodes.Invalid, "The item from the phone couldn't be read.");
        }

        var isV2 = SyncEnvelope.IsV2(text);
        if (!isV2 && !hasKind)
            return OpenCapture(serverId, text, held, plain, Fail);

        PhoneOp op;
        try
        {
            op = JsonSerializer.Deserialize<PhoneOp>(plain, SyncJson.Options) ?? throw new JsonException("The op is null.");
        }
        catch (JsonException)
        {
            return Fail(PhoneOpCodes.Invalid, "The item from the phone couldn't be read.");
        }

        if (string.IsNullOrWhiteSpace(op.OpId))
            return Fail(PhoneOpCodes.Invalid, "The item from the phone has no id, so it can't be checked against what's already in the books.");
        // The label is checked by the seal, so a different id inside means the op was moved from another envelope.
        if (isV2 && claimedId != op.OpId)
            return Fail(PhoneOpCodes.DecryptFailed, "The item from the phone doesn't match its label.", op.OpId, op);
        if (!PhoneOpKinds.IsKnown(op.Kind))
            return Fail(PhoneOpCodes.UnsupportedKind, NewerVersionMessage, op.OpId, op);
        if (!FitsSchema(plain, typeof(PhoneOp)))
            return Fail(PhoneOpCodes.UnsupportedKind, NewerVersionMessage, op.OpId, op);

        var payloadType = PayloadType(op.Kind);
        object payload;
        try
        {
            payload = op.Data.ValueKind == JsonValueKind.Undefined
                ? throw new JsonException("The op has no data.")
                : op.Data.Deserialize(payloadType, SyncJson.Options) ?? throw new JsonException("The op's data is null.");
        }
        catch (JsonException)
        {
            return Fail(PhoneOpCodes.Invalid, "The item from the phone couldn't be read.", op.OpId, op);
        }

        if (!FitsSchema(op.Data, payloadType))
            return Fail(PhoneOpCodes.UnsupportedKind, NewerVersionMessage, op.OpId, op);

        return new OpenedPhoneItem { ServerId = serverId, Ciphertext = text, Held = held, Op = op, Payload = payload, OpId = op.OpId };
    }

    private static OpenedPhoneItem OpenCapture(long serverId, string text, HeldPhoneItem? held, byte[] plain,
        Func<string, string, string?, PhoneOp?, OpenedPhoneItem> fail)
    {
        CapturedTransaction? capture;
        try
        {
            capture = JsonSerializer.Deserialize<CapturedTransaction>(plain, CaptureOptions);
        }
        catch (JsonException)
        {
            return fail(PhoneOpCodes.Invalid, "The item from the phone couldn't be read.", null, null);
        }

        if (capture == null)
            return fail(PhoneOpCodes.Invalid, "The item from the phone couldn't be read.", null, null);

        var scanUid = NullIfBlank(capture.ScanUid);
        // A capture type added after this version is held, because booking it as an expense could misfile it.
        if (!Enum.IsDefined(capture.Type))
            return fail(PhoneOpCodes.UnsupportedKind, NewerVersionMessage, scanUid, null);

        return new OpenedPhoneItem { ServerId = serverId, Ciphertext = text, Held = held, Capture = capture, OpId = scanUid };
    }

    private static Type PayloadType(string kind) => kind switch
    {
        PhoneOpKinds.ExpenseAdd or PhoneOpKinds.RevenueAdd => typeof(TransactionAddData),
        PhoneOpKinds.TripAdd => typeof(TripAddData),
        PhoneOpKinds.ReceiptAttach => typeof(ReceiptAttachData),
        PhoneOpKinds.PaymentRecord => typeof(PaymentRecordData),
        PhoneOpKinds.InvoiceCreate => typeof(InvoiceCreateData),
        PhoneOpKinds.InvoiceRemind => typeof(InvoiceRemindData),
        PhoneOpKinds.OpCancel => typeof(OpCancelData),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a phone op kind.")
    };

    // A field this version has no place for means a newer phone, and booking without it could lose what it says.
    private static bool FitsSchema(byte[] json, Type type)
    {
        try
        {
            JsonSerializer.Deserialize(json, type, StrictOptions);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool FitsSchema(JsonElement json, Type type)
    {
        try
        {
            json.Deserialize(type, StrictOptions);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string DecryptMessage(string code) => code switch
    {
        EnvelopeException.KeyMismatch => "It was locked with a different sync key, so this computer can't open it.",
        EnvelopeException.Tampered => "It doesn't open with this company's sync key. It may have been damaged on the way.",
        EnvelopeException.WrongCompany => "It belongs to a different company.",
        _ => "It isn't in a form this version of Argo Books can read."
    };

    private static JsonSerializerOptions CreateStrictOptions()
    {
        var options = new JsonSerializerOptions(SyncJson.Options) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }

    // Phones on sync v1 write the capture type as a number.
    private static JsonSerializerOptions CreateCaptureOptions()
    {
        var options = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }

    #endregion

    #region Rates

    /// <summary>The currencies and dates the items convert to USD at, so their rates can be fetched before booking.</summary>
    public IReadOnlyList<(string Currency, DateTime Date)> RatesNeeded(IEnumerable<OpenedPhoneItem> items)
    {
        var needed = new HashSet<(string, DateTime)>();
        foreach (var item in items)
        {
            switch (item.Payload)
            {
                case TransactionAddData add when add.Date != default && TryCurrency(add.Currency, out var currency):
                    needed.Add((currency, ToDate(add.Date)));
                    break;
                case PaymentRecordData pay when pay.Date != default && _data.GetInvoice(pay.InvoiceId) is { } invoice:
                    needed.Add((PaymentCurrency(invoice), ToDate(pay.Date)));
                    break;
            }

            if (item.Capture is { Trip: null } capture)
                needed.Add((CompanyCurrency, capture.Date));
        }

        return needed.Where(n => !UsdConversion.IsUsd(n.Item1)).ToList();
    }

    #endregion

    #region Applying

    /// <summary>Books each item in order, each one whole or not at all, and says what became of it.</summary>
    public PhoneApplyBatch Apply(IReadOnlyList<OpenedPhoneItem> items)
    {
        var batch = new PhoneApplyBatch();
        var phoneIds = PhoneIdIndex();
        // The same op can arrive more than once, so only the newest copy of an op is booked.
        var newest = new Dictionary<string, OpenedPhoneItem>(StringComparer.Ordinal);
        foreach (var item in items.Where(CanStandIn))
            newest[item.OpId!] = item;

        // Edits and cancels in this run are known before anything is booked, so an earlier version or a cancelled item is never booked first.
        _replacedInRun.Clear();
        _cancelledInRun.Clear();
        foreach (var item in items.Where(i => i.FailureCode == null && i.Op != null))
        {
            if (item.Payload is OpCancelData cancel)
                _cancelledInRun.UnionWith(cancel.OpIds.Where(id => !string.IsNullOrWhiteSpace(id)));
            else if (item.Op!.Replaces is { Count: > 0 } replaces)
                _replacedInRun.UnionWith(replaces.Where(id => !string.IsNullOrWhiteSpace(id) && id != item.Op.OpId));
        }

        foreach (var item in items)
        {
            var applied = new AppliedPhoneItem { ServerId = item.ServerId, IsRetry = item.Held != null, OpId = item.OpId, Kind = item.Kind };
            batch.Items.Add(applied);
            if (CanStandIn(item) && !ReferenceEquals(newest[item.OpId!], item))
            {
                applied.Outcome = PhoneItemOutcome.Duplicate;
                continue;
            }

            try
            {
                ApplyItem(batch, applied, item, phoneIds);
            }
            catch (Exception ex)
            {
                batch.Errors.Add(ex);
                Hold(batch, applied, item, PhoneOpCodes.Error, ErrorMessage);
            }
        }
        return batch;
    }

    private readonly HashSet<string> _replacedInRun = new(StringComparer.Ordinal);
    private readonly HashSet<string> _cancelledInRun = new(StringComparer.Ordinal);

    private void ApplyItem(PhoneApplyBatch batch, AppliedPhoneItem applied, OpenedPhoneItem item, Dictionary<string, PhoneRecordRef> phoneIds)
    {
        // A held item the user discarded while the run was opening it stays discarded.
        if (item.Held != null && !_data.PhoneSync.Held.Contains(item.Held))
        {
            applied.Outcome = PhoneItemOutcome.Duplicate;
            return;
        }

        if (item.Held == null && !TakeHeldPlace(batch, item))
        {
            applied.Outcome = PhoneItemOutcome.Duplicate;
            applied.OfHeldItem = _data.PhoneSync.Held.Any(h => h.ServerId == item.ServerId);
            return;
        }

        if (item.FailureCode != null)
        {
            // Holding a copy of an op already booked would show the phone a held result in place of the booked one.
            if (item.OpId != null && _data.PhoneSync.AppliedOpIds.Contains(item.OpId))
                Duplicate(batch, applied, item);
            else
                Hold(batch, applied, item, item.FailureCode, item.FailureMessage);
            return;
        }

        if (item.Capture != null)
        {
            ApplyCapture(batch, applied, item, item.Capture, phoneIds);
            return;
        }

        var op = item.Op!;
        if (item.Payload is OpCancelData cancelData)
        {
            if (_data.PhoneSync.AppliedOpIds.Contains(op.OpId) || _data.PhoneSync.Rejected.ContainsKey(op.OpId))
                Duplicate(batch, applied, item);
            else
                Cancel(batch, applied, item, cancelData, phoneIds);
            return;
        }

        if (_data.PhoneSync.AppliedOpIds.Contains(op.OpId))
        {
            AlreadyBooked(batch, applied, item, op.OpId, phoneIds.GetValueOrDefault(op.OpId));
            return;
        }

        // An op refused once is answered the same way, so a copy sent again after its result was trimmed is never booked.
        if (_data.PhoneSync.Rejected.TryGetValue(op.OpId, out var refused) && !phoneIds.ContainsKey(op.OpId))
        {
            Reject(batch, applied, item, Copy(refused));
            return;
        }

        if (!phoneIds.ContainsKey(op.OpId))
        {
            if (_data.PhoneSync.CancelledOpIds.Contains(op.OpId) || _cancelledInRun.Contains(op.OpId))
            {
                _data.PhoneSync.CancelledOpIds.Add(op.OpId);
                Reject(batch, applied, item, PhoneOpCodes.Cancelled, CancelledMessage);
                return;
            }

            if (_data.PhoneSync.ReplacedOpIds.Contains(op.OpId) || _replacedInRun.Contains(op.OpId))
            {
                _data.PhoneSync.ReplacedOpIds.Add(op.OpId);
                Reject(batch, applied, item, PhoneOpCodes.Replaced, ReplacedMessage);
                return;
            }
        }

        if (phoneIds.TryGetValue(op.OpId, out var existing))
        {
            // An invoice saved without its email yet is sent now, rather than counted as done.
            if (item.Payload is InvoiceCreateData { Send: true } create && existing.Kind == PhoneRecordKinds.Invoice)
            {
                QueueSend(batch, applied, item, existing.Id, create.SendTo, create.Message, reminder: false, BookedResult(op.OpId, existing));
                return;
            }

            AlreadyBooked(batch, applied, item, op.OpId, existing);
            return;
        }

        // A scan the phone sent on sync v1 keeps its scan id as its op id once the phone moves it to sync v2.
        if (_data.IngestedScanUids.Contains(op.OpId))
        {
            AlreadyBooked(batch, applied, item, op.OpId, null);
            return;
        }

        if (op.Replaces is { Count: > 0 } && !TakeEarlierVersionsPlace(batch, applied, item, op.Replaces, phoneIds))
            return;

        if (FromAnotherCopy(op, item.Payload))
        {
            Hold(batch, applied, item, PhoneOpCodes.OtherCopy, OtherCopyMessage);
            return;
        }

        switch (item.Payload)
        {
            case TransactionAddData add:
                BookTransaction(batch, applied, item, add, op.Kind == PhoneOpKinds.ExpenseAdd, phoneIds);
                break;
            case TripAddData trip:
                BookTrip(batch, applied, item, trip, phoneIds);
                break;
            case ReceiptAttachData attach:
                AttachReceipt(batch, applied, item, attach, phoneIds);
                break;
            case PaymentRecordData payment:
                RecordPayment(batch, applied, item, payment, phoneIds);
                break;
            case InvoiceCreateData invoice:
                CreateInvoice(batch, applied, item, invoice, phoneIds);
                break;
            case InvoiceRemindData remind:
                RemindInvoice(batch, applied, item, remind);
                break;
            default:
                Hold(batch, applied, item, PhoneOpCodes.UnsupportedKind, NewerVersionMessage);
                break;
        }
    }

    public const string CancelledMessage = "Discarded on your phone.";
    public const string ReplacedMessage = "Replaced by your later edit.";
    public const string AlreadyBookedMessage = "Already booked on your computer.";
    public const string OtherCopyMessage =
        "It was made while your phone showed another copy of these books, so what it points to may be different here. Check it on your phone and send it again.";
    public const string InvoiceChangedMessage =
        "The invoice changed on your computer after your phone showed it. Check it on your phone and send it again.";
    public const string CheckTaxMessage = "Check the tax: it's as much as the total or more.";
    public const string PaymentRecordedMessage = "A payment was recorded on your computer since this one; check it.";

    /// <summary>Drops every version of an item the phone discarded, unless one is already in the books.</summary>
    private void Cancel(PhoneApplyBatch batch, AppliedPhoneItem applied, OpenedPhoneItem item, OpCancelData d, Dictionary<string, PhoneRecordRef> phoneIds)
    {
        var opId = item.Op!.OpId;
        var now = _utcNow();
        var ids = d.OpIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToList();
        var booked = ids.FirstOrDefault(id => _data.PhoneSync.AppliedOpIds.Contains(id) || phoneIds.ContainsKey(id));
        if (booked != null)
        {
            var record = phoneIds.GetValueOrDefault(booked);
            Reject(batch, applied, item, new PhoneOpResult
            {
                OpId = opId, Code = PhoneOpCodes.Conflict, Message = AlreadyBookedMessage,
                RecordKind = record?.Kind, RecordId = record?.Id, RecordLabel = record?.Label, At = now
            });
            return;
        }

        foreach (var id in ids)
        {
            _data.PhoneSync.CancelledOpIds.Add(id);
            _data.PhoneSync.Held.RemoveAll(h => h.OpId == id);
            _data.PhoneSync.AddResult(new PhoneOpResult { OpId = id, Status = PhoneOpStatus.Rejected, Code = PhoneOpCodes.Cancelled, Message = CancelledMessage, At = now }, now);
        }

        Book(batch, applied, item, new PhoneOpResult { OpId = opId, Status = PhoneOpStatus.Booked, Code = PhoneOpCodes.Cancelled, Message = CancelledMessage, At = now },
            phoneIds: null);
    }

    /// <summary>Sets the earlier versions of an edited item aside, or refuses the edit when one of them is already in the books.</summary>
    private bool TakeEarlierVersionsPlace(PhoneApplyBatch batch, AppliedPhoneItem applied, OpenedPhoneItem item, List<string> replaces,
        Dictionary<string, PhoneRecordRef> phoneIds)
    {
        var earlier = replaces.Where(id => !string.IsNullOrWhiteSpace(id) && id != item.Op!.OpId).Distinct(StringComparer.Ordinal).ToList();
        var booked = earlier.FirstOrDefault(id => _data.PhoneSync.AppliedOpIds.Contains(id) || phoneIds.ContainsKey(id));
        if (booked != null)
        {
            var record = phoneIds.GetValueOrDefault(booked);
            Reject(batch, applied, item, new PhoneOpResult
            {
                OpId = item.Op!.OpId, Code = PhoneOpCodes.Conflict,
                Message = "The earlier version was already added to your books on your computer, so this edit wasn't. Change it there.",
                RecordKind = record?.Kind, RecordId = record?.Id, RecordLabel = record?.Label, At = _utcNow()
            });
            return false;
        }

        var now = _utcNow();
        foreach (var id in earlier)
        {
            if (!_data.PhoneSync.ReplacedOpIds.Add(id))
                continue;
            if (_data.PhoneSync.Held.RemoveAll(h => h.OpId == id) > 0 || _data.PhoneSync.RecentResults.Any(r => r.OpId == id))
                _data.PhoneSync.AddResult(new PhoneOpResult { OpId = id, Status = PhoneOpStatus.Rejected, Code = PhoneOpCodes.Replaced, Message = ReplacedMessage, At = now }, now);
            batch.Changed = true;
        }

        return true;
    }

    /// <summary>Whether the phone made the op from another copy of the books and it names records there by id, which may be different records here.</summary>
    private bool FromAnotherCopy(PhoneOp op, object? payload)
    {
        var lineage = _data.Settings.MobileSync.LineageId;
        if (string.IsNullOrEmpty(op.BaseLineageId) || string.IsNullOrEmpty(lineage) || op.BaseLineageId == lineage)
            return false;

        return payload switch
        {
            TransactionAddData t => !string.IsNullOrWhiteSpace(t.CounterpartyId) || t.Lines.Any(l => !string.IsNullOrWhiteSpace(l.ProductId))
                                    || !string.IsNullOrWhiteSpace(t.ProductId),
            TripAddData trip => !string.IsNullOrWhiteSpace(trip.CarId),
            ReceiptAttachData => true,
            // An invoice the phone saw unchanged, as its revision proves, is the same invoice here.
            PaymentRecordData p => !SameInvoiceRevision(p.InvoiceId, p.InvoiceRevision),
            InvoiceRemindData r => !SameInvoiceRevision(r.InvoiceId, r.InvoiceRevision),
            InvoiceCreateData c => !string.IsNullOrWhiteSpace(c.CustomerId) || c.Lines.Any(l => !string.IsNullOrWhiteSpace(l.ProductId)),
            _ => false
        };
    }

    private bool SameInvoiceRevision(string? invoiceId, string? revision) =>
        !string.IsNullOrEmpty(revision) && _data.GetInvoice(invoiceId ?? string.Empty) is { } invoice && SnapshotBuilderV2.InvoiceRevision(invoice) == revision;

    /// <summary>Whether the invoice changed on the computer since the phone showed it, judged by the revision the phone sent; a phone that sent none can't say.</summary>
    private static bool InvoiceChanged(Invoice invoice, string? revision) =>
        !string.IsNullOrEmpty(revision) && SnapshotBuilderV2.InvoiceRevision(invoice) != revision;

    private static PhoneOpResult Copy(PhoneOpResult result) => new()
    {
        OpId = result.OpId, Status = result.Status, Code = result.Code, Message = result.Message,
        RecordKind = result.RecordKind, RecordId = result.RecordId, RecordLabel = result.RecordLabel, At = result.At
    };

    /// <summary>Whether a pulled item is booked rather than counted as a copy of a held one; an edited copy of a held op takes its place.</summary>
    private bool TakeHeldPlace(PhoneApplyBatch batch, OpenedPhoneItem item)
    {
        var held = _data.PhoneSync.Held;
        // The same queue item comes back when the server never heard that it was held.
        if (held.Any(h => h.ServerId == item.ServerId && h.Ciphertext == item.Ciphertext))
            return false;
        if (item.OpId == null || !held.Any(h => h.OpId == item.OpId))
            return true;
        if (!CanStandIn(item))
            return false;

        held.RemoveAll(h => h.OpId == item.OpId);
        batch.Changed = true;
        return true;
    }

    // Only a copy that opened with this company's key may take the place of another copy of the same op.
    private static bool CanStandIn(OpenedPhoneItem item) =>
        item.OpId != null && (item.Op != null || item.Capture != null) && item.FailureCode != PhoneOpCodes.DecryptFailed;

    #endregion

    #region v1 captures

    private void ApplyCapture(PhoneApplyBatch batch, AppliedPhoneItem applied, OpenedPhoneItem item, CapturedTransaction capture,
        Dictionary<string, PhoneRecordRef> phoneIds)
    {
        var scanUid = NullIfBlank(capture.ScanUid);
        if (scanUid != null && (_data.PhoneSync.AppliedOpIds.Contains(scanUid) || phoneIds.ContainsKey(scanUid)
                                || _data.IngestedScanUids.Contains(scanUid)))
        {
            AlreadyBooked(batch, applied, item, scanUid, phoneIds.GetValueOrDefault(scanUid));
            return;
        }

        var savepoint = new CompanySavepoint(_data);
        string? id;
        try
        {
            id = CaptureIngestService.Ingest(_data, capture, _rules, _rateFor);
        }
        catch (ArgumentException)
        {
            Rollback(batch, savepoint);
            // A phone on sync v1 forgets what it sent, so a capture that can't be booked is kept rather than refused.
            Hold(batch, applied, item, PhoneOpCodes.Invalid, capture.Trip != null
                ? "The trip needs a distance above zero, where it went and what it was for."
                : "The receipt's total must be above zero.");
            return;
        }
        catch (Exception ex)
        {
            batch.Errors.Add(ex);
            Rollback(batch, savepoint);
            Hold(batch, applied, item, PhoneOpCodes.Error, ErrorMessage);
            return;
        }

        if (id == null)
        {
            if (scanUid != null)
                AlreadyBooked(batch, applied, item, scanUid, null);
            else
                Duplicate(batch, applied, item);
            return;
        }

        var kind = capture.Trip != null ? PhoneRecordKinds.Trip
            : capture.Type == CapturedTransactionType.Revenue ? PhoneRecordKinds.Revenue : PhoneRecordKinds.Expense;
        var label = capture.Trip?.WhereTo ?? capture.SupplierOrCustomer;
        if (scanUid == null)
        {
            RemoveHeld(item);
            batch.Changed = true;
            applied.Outcome = PhoneItemOutcome.Booked;
            return;
        }

        Book(batch, applied, item, new PhoneOpResult
        {
            OpId = scanUid,
            Status = PhoneOpStatus.Booked,
            RecordKind = kind,
            RecordId = id,
            RecordLabel = NullIfBlank(label),
            At = _utcNow()
        }, phoneIds);
    }

    #endregion

    #region expense.add and revenue.add

    /// <summary>One line to book; a line in the new category is filed under the product named after the category the phone named.</summary>
    private sealed record LinePlan(Product? Product, string? NewProductName, string Description, decimal Quantity, decimal UnitPrice, bool InNewCategory = false);

    private void BookTransaction(PhoneApplyBatch batch, AppliedPhoneItem applied, OpenedPhoneItem item, TransactionAddData d, bool isExpense,
        Dictionary<string, PhoneRecordRef> phoneIds)
    {
        var opId = item.Op!.OpId;
        if (d.Date == default)
        {
            Reject(batch, applied, item, PhoneOpCodes.Invalid, "The date is missing.");
            return;
        }

        var date = ToDate(d.Date);
        if (d.Total <= 0)
        {
            Reject(batch, applied, item, PhoneOpCodes.Invalid, "The total must be above zero.");
            return;
        }

        if (d.Tax < 0)
        {
            Reject(batch, applied, item, PhoneOpCodes.Invalid, "The tax must be between zero and the total.");
            return;
        }

        // Tax as large as the total is almost always a misread total or tax, so the user checks it before it reaches the books.
        if (d.Tax >= d.Total)
        {
            Hold(batch, applied, item, PhoneOpCodes.CheckTax, CheckTaxMessage);
            return;
        }

        if (!TryCurrency(d.Currency, out var currency))
        {
            Reject(batch, applied, item, PhoneOpCodes.Invalid, $"Argo Books doesn't know the currency {d.Currency}.");
            return;
        }

        if (!TryPaymentMethod(d.PaymentMethod, out var method))
        {
            Reject(batch, applied, item, PhoneOpCodes.Invalid, $"Argo Books doesn't know the payment method {d.PaymentMethod}.");
            return;
        }

        if (FiledPeriodLock.IsLocked(_data, date))
        {
            Reject(batch, applied, item, PhoneOpCodes.Conflict,
                "That date is in a sales tax return that's already filed. Change the date and send it again.");
            return;
        }

        string? counterpartyId = null;
        string? counterpartyName = null;
        string? newCounterparty = null;
        if (!string.IsNullOrWhiteSpace(d.CounterpartyId))
        {
            var picked = CounterpartyById(isExpense, d.CounterpartyId);
            if (picked == null && string.IsNullOrWhiteSpace(d.CounterpartyName))
            {
                Reject(batch, applied, item, PhoneOpCodes.NotFound, isExpense
                    ? "That supplier is no longer in the books."
                    : "That customer is no longer in the books.");
                return;
            }

            counterpartyId = picked?.Id;
            counterpartyName = picked?.Name;
        }

        if (counterpartyId == null && !string.IsNullOrWhiteSpace(d.CounterpartyName))
        {
            var name = d.CounterpartyName.Trim();
            var match = CounterpartyByName(isExpense, name);
            counterpartyId = match?.Id;
            counterpartyName = match?.Name ?? name;
            if (match == null)
                newCounterparty = name;
        }

        byte[]? photo = null;
        if (d.Receipt != null && !TryDecode(d.Receipt.Base64, out photo))
        {
            Reject(batch, applied, item, PhoneOpCodes.Invalid, "The photo couldn't be read.");
            return;
        }

        var type = isExpense ? CategoryType.Expense : CategoryType.Revenue;
        Product? recordProduct = null;
        if (!string.IsNullOrWhiteSpace(d.ProductId))
        {
            recordProduct = _data.GetProduct(d.ProductId);
            if (recordProduct == null)
            {
                Reject(batch, applied, item, PhoneOpCodes.NotFound, "A product on it is no longer in the books.");
                return;
            }
        }

        var newCategory = recordProduct == null && !string.IsNullOrWhiteSpace(d.NewCategoryName) ? d.NewCategoryName.Trim() : null;
        var amount = d.Total - d.Tax > 0 ? d.Total - d.Tax : d.Total;
        var lines = new List<LinePlan>();
        foreach (var line in d.Lines ?? [])
        {
            var product = recordProduct;
            if (!string.IsNullOrWhiteSpace(line.ProductId))
            {
                product = _data.GetProduct(line.ProductId);
                if (product == null)
                {
                    Reject(batch, applied, item, PhoneOpCodes.NotFound, "A product on it is no longer in the books.");
                    return;
                }
            }

            var quantity = line.Quantity > 0 ? line.Quantity : 1;
            if (product == null && newCategory != null)
            {
                lines.Add(new LinePlan(null, null, string.IsNullOrWhiteSpace(line.Description) ? newCategory : line.Description.Trim(), quantity, line.UnitPrice, InNewCategory: true));
                continue;
            }

            var description = string.IsNullOrWhiteSpace(line.Description) ? product?.Name ?? string.Empty : line.Description.Trim();
            if (product == null && description.Length == 0)
                continue;
            product ??= FindProduct(type, description);
            lines.Add(new LinePlan(product, product == null ? description : null, description, quantity, line.UnitPrice));
        }

        if (lines.Count == 0)
        {
            var description = string.IsNullOrWhiteSpace(d.Description) ? recordProduct?.Name ?? newCategory ?? string.Empty : d.Description.Trim();
            var product = recordProduct ?? (description.Length > 0 && newCategory == null ? FindProduct(type, description) : null);
            lines.Add(newCategory != null
                ? new LinePlan(null, null, description, 1, amount, InNewCategory: true)
                : product != null || description.Length > 0
                    ? new LinePlan(product, product == null ? description : null, description.Length > 0 ? description : product!.Name, 1, amount)
                    : new LinePlan(null, null, counterpartyName ?? "Receipt", 1, amount));
        }

        var recordDescription = string.IsNullOrWhiteSpace(d.Description) ? lines[0].Description : d.Description.Trim();
        var notes = string.IsNullOrWhiteSpace(d.Notes) ? string.Empty : d.Notes.Trim();
        var taxNumber = isExpense ? NullIfBlank(d.SupplierTaxNumber?.Trim()) : null;

        Commit(batch, applied, item, phoneIds, savepoint =>
        {
            var ids = new IdGenerator(_data);
            // The scanned tax number goes only where the supplier has none, never into notes the books might share.
            if (taxNumber != null && newCounterparty == null && counterpartyId != null && _data.GetSupplier(counterpartyId) is { } known
                && string.IsNullOrWhiteSpace(known.TaxNumber))
            {
                known.TaxNumber = taxNumber;
                savepoint.OnRollback(() => known.TaxNumber = string.Empty);
            }
            if (newCounterparty != null)
            {
                if (isExpense)
                {
                    var supplier = new Supplier { Id = ids.NextSupplierId(), Name = newCounterparty, TaxNumber = taxNumber ?? string.Empty };
                    _data.Suppliers.Add(supplier);
                    counterpartyId = supplier.Id;
                }
                else
                {
                    var customer = new Customer { Id = ids.NextCustomerId(), Name = newCounterparty };
                    _data.Customers.Add(customer);
                    counterpartyId = customer.Id;
                }
            }

            Product NewProduct(string name, Category under, decimal price)
            {
                var product = new Product
                {
                    Id = ids.NextProductId(),
                    Name = name,
                    CategoryId = under.Id,
                    Type = type,
                    UnitPrice = isExpense ? 0 : price,
                    CostPrice = isExpense ? price : 0
                };
                _data.Products.Add(product);
                return product;
            }

            // A category the phone named is filed through a product of the same name, which the phone shows as just the category.
            Product? categoryProduct = null;
            if (newCategory != null)
            {
                var named = ImportLookup.FindOrCreateCategory(_data, type, newCategory, out _);
                categoryProduct = _data.Products.FirstOrDefault(p => p.Type == type && p.CategoryId == named.Id && SameName(p.Name, named.Name))
                                  ?? NewProduct(named.Name, named, 0);
            }

            Category? category = null;
            var made = new Dictionary<string, Product>(StringComparer.OrdinalIgnoreCase);
            var lineItems = lines.Select(plan =>
            {
                var product = plan.InNewCategory ? categoryProduct : plan.Product;
                if (product == null && plan.NewProductName != null && !made.TryGetValue(plan.NewProductName, out product))
                {
                    category ??= DefaultCategory(type);
                    product = NewProduct(plan.NewProductName, category, plan.UnitPrice);
                    made[plan.NewProductName] = product;
                }

                return new LineItem { ProductId = product?.Id, Description = plan.Description, Quantity = plan.Quantity, UnitPrice = plan.UnitPrice };
            }).ToList();

            var now = _utcNow();
            var recordId = isExpense ? ids.NextExpenseId(date) : ids.NextRevenueId(date);
            var receiptId = photo != null ? ids.NextReceiptId() : null;
            Transaction txn = isExpense
                ? new Expense { SupplierId = counterpartyId }
                : new Revenue { CustomerId = counterpartyId, Subtotal = amount, PaymentStatus = RevenuePaymentStatus.Paid };
            txn.Id = recordId;
            txn.ImportSource = d.Source == PhoneOpSources.Scan ? ImportTracking.ReceiptScan : null;
            txn.Date = date;
            txn.Description = recordDescription;
            txn.LineItems = lineItems;
            txn.Quantity = lineItems.Sum(li => li.Quantity);
            txn.UnitPrice = lineItems.Average(li => li.UnitPrice);
            txn.Amount = amount;
            txn.TaxRate = d.Total - d.Tax > 0 && d.Tax > 0 ? d.Tax / (d.Total - d.Tax) * 100 : 0;
            txn.TaxAmount = d.Tax;
            txn.Total = d.Total;
            txn.PaymentMethod = method;
            txn.ReferenceNumber = d.ReceiptNumber?.Trim() ?? string.Empty;
            txn.Notes = notes;
            txn.ReceiptId = receiptId;
            txn.PhoneUid = opId;
            txn.CreatedAt = now;
            txn.UpdatedAt = now;
            ScannedTaxMatcher.Apply(_data, txn, d.TaxLines ?? [], _rules, newScan: true);
            txn.OriginalCurrency = currency;
            UsdConversion.Apply(_data, txn, _rateFor(currency, date));

            if (txn is Expense expense)
                _data.Expenses.Add(expense);
            else
                _data.Revenues.Add((Revenue)txn);

            if (photo != null)
                _data.Receipts.Add(BuildReceipt(receiptId!, txn, isExpense ? "Expense" : "Revenue", d.Receipt!, photo, counterpartyName, opId, now));

            return new PhoneOpResult
            {
                OpId = opId,
                Status = PhoneOpStatus.Booked,
                RecordKind = isExpense ? PhoneRecordKinds.Expense : PhoneRecordKinds.Revenue,
                RecordId = recordId,
                RecordLabel = counterpartyName ?? recordDescription,
                At = now
            };
        });
    }

    private Product? FindProduct(CategoryType type, string name) =>
        _data.Products.FirstOrDefault(p => p.Type == type && SameName(p.Name, name));

    private (string Id, string Name)? CounterpartyById(bool isExpense, string id)
    {
        if (isExpense)
            return _data.GetSupplier(id) is { } supplier ? (supplier.Id, supplier.Name) : null;
        return _data.GetCustomer(id) is { } customer ? (customer.Id, customer.Name) : null;
    }

    private (string Id, string Name)? CounterpartyByName(bool isExpense, string name)
    {
        if (isExpense)
            return _data.Suppliers.FirstOrDefault(s => SameName(s.Name, name)) is { } supplier ? (supplier.Id, supplier.Name) : null;
        return _data.Customers.FirstOrDefault(c => SameName(c.Name, name)) is { } customer ? (customer.Id, customer.Name) : null;
    }

    /// <summary>The category new products are filed under, as the desktop's receipt flow picks it.</summary>
    private Category DefaultCategory(CategoryType type)
    {
        var existing = _data.Categories.FirstOrDefault(c => c.Type == type);
        if (existing != null)
            return existing;

        var category = new Category
        {
            Id = new IdGenerator(_data).NextCategoryId(type),
            Name = type == CategoryType.Revenue ? "General Sales" : "General Expenses",
            Type = type
        };
        _data.Categories.Add(category);
        return category;
    }

    #endregion

    #region trip.add

    private void BookTrip(PhoneApplyBatch batch, AppliedPhoneItem applied, OpenedPhoneItem item, TripAddData d,
        Dictionary<string, PhoneRecordRef> phoneIds)
    {
        var opId = item.Op!.OpId;
        if (d.Date == default)
        {
            Reject(batch, applied, item, PhoneOpCodes.Invalid, "The date is missing.");
            return;
        }

        var distance = MileageLog.RoundDistance(d.Distance);
        if (distance <= 0)
        {
            Reject(batch, applied, item, PhoneOpCodes.Invalid, "The distance must be above zero.");
            return;
        }

        if (string.IsNullOrWhiteSpace(d.WhereTo) || string.IsNullOrWhiteSpace(d.Purpose))
        {
            Reject(batch, applied, item, PhoneOpCodes.Invalid, "A trip needs where it went and what it was for.");
            return;
        }

        Car? car = null;
        if (!string.IsNullOrWhiteSpace(d.CarId))
        {
            car = _data.Cars.FirstOrDefault(c => c.Id == d.CarId);
            if (car == null)
            {
                Reject(batch, applied, item, PhoneOpCodes.NotFound, "That car is no longer in the books.");
                return;
            }
        }

        Commit(batch, applied, item, phoneIds, _ =>
        {
            var carId = (car ?? MileageLog.EnsureMainCar(_data)).Id;
            var id = new IdGenerator(_data).NextTripId();
            var now = _utcNow();
            var whereTo = d.WhereTo.Trim();
            _data.Trips.Add(new Trip
            {
                Id = id,
                CarId = carId,
                Date = ToDate(d.Date),
                WhereTo = whereTo,
                Purpose = d.Purpose.Trim(),
                Distance = distance,
                PhoneUid = opId,
                CreatedAt = now
            });

            return new PhoneOpResult
            {
                OpId = opId,
                Status = PhoneOpStatus.Booked,
                RecordKind = PhoneRecordKinds.Trip,
                RecordId = id,
                RecordLabel = whereTo,
                At = now
            };
        });
    }

    #endregion

    #region receipt.attach

    private void AttachReceipt(PhoneApplyBatch batch, AppliedPhoneItem applied, OpenedPhoneItem item, ReceiptAttachData d,
        Dictionary<string, PhoneRecordRef> phoneIds)
    {
        var opId = item.Op!.OpId;
        var isExpense = string.Equals(d.TransactionKind, PhoneRecordKinds.Expense, StringComparison.OrdinalIgnoreCase);
        if (!isExpense && !string.Equals(d.TransactionKind, PhoneRecordKinds.Revenue, StringComparison.OrdinalIgnoreCase))
        {
            Reject(batch, applied, item, PhoneOpCodes.Invalid, "A receipt can only be added to an expense or a sale.");
            return;
        }

        Transaction? txn = isExpense
            ? _data.Expenses.FirstOrDefault(e => e.Id == d.TransactionId)
            : _data.Revenues.FirstOrDefault(r => r.Id == d.TransactionId);
        if (txn == null)
        {
            Reject(batch, applied, item, PhoneOpCodes.NotFound, isExpense
                ? "That expense is no longer in the books."
                : "That sale is no longer in the books.");
            return;
        }

        var transactionType = isExpense ? "Expense" : "Revenue";
        if (_data.ReceiptsFor(txn, transactionType).Count > 0
            || (!string.IsNullOrEmpty(txn.ReceiptId) && _data.GetReceipt(txn.ReceiptId) != null))
        {
            Reject(batch, applied, item, PhoneOpCodes.Conflict, "It already has a receipt.");
            return;
        }

        if (!TryDecode(d.Receipt?.Base64, out var photo))
        {
            Reject(batch, applied, item, PhoneOpCodes.Invalid, "The photo couldn't be read.");
            return;
        }

        var counterparty = txn is Expense expense
            ? _data.GetSupplier(expense.SupplierId ?? string.Empty)?.Name
            : _data.GetCustomer(((Revenue)txn).CustomerId ?? string.Empty)?.Name;

        Commit(batch, applied, item, phoneIds, savepoint =>
        {
            var receiptId = new IdGenerator(_data).NextReceiptId();
            var now = _utcNow();
            var previous = txn.ReceiptId;
            savepoint.OnRollback(() => txn.ReceiptId = previous);
            _data.Receipts.Add(BuildReceipt(receiptId, txn, transactionType, d.Receipt!, photo!, counterparty, opId, now));
            txn.ReceiptId = receiptId;

            return new PhoneOpResult
            {
                OpId = opId,
                Status = PhoneOpStatus.Booked,
                RecordKind = PhoneRecordKinds.Receipt,
                RecordId = receiptId,
                RecordLabel = string.IsNullOrWhiteSpace(txn.Description) ? txn.Id : txn.Description,
                At = now
            };
        });
    }

    private static Receipt BuildReceipt(string receiptId, Transaction txn, string transactionType, PhoneReceiptFile file, byte[] photo,
        string? counterparty, string opId, DateTime now)
    {
        var fileName = string.IsNullOrWhiteSpace(file.FileName) ? "receipt.jpg" : Path.GetFileName(file.FileName.Trim());
        return new Receipt
        {
            Id = receiptId,
            TransactionId = txn.Id,
            TransactionType = transactionType,
            FileName = fileName,
            FileType = string.IsNullOrWhiteSpace(file.MimeType) ? MimeTypes.For(fileName) : file.MimeType.Trim(),
            FileSize = photo.Length,
            FileData = Convert.ToBase64String(photo),
            Amount = txn.Total,
            Date = txn.Date,
            Supplier = counterparty ?? string.Empty,
            Source = ReceiptSource,
            PhoneUid = opId,
            CreatedAt = now
        };
    }

    #endregion

    #region payment.record

    private void RecordPayment(PhoneApplyBatch batch, AppliedPhoneItem applied, OpenedPhoneItem item, PaymentRecordData d,
        Dictionary<string, PhoneRecordRef> phoneIds)
    {
        var opId = item.Op!.OpId;
        var invoice = _data.GetInvoice(d.InvoiceId ?? string.Empty);
        if (invoice == null)
        {
            Reject(batch, applied, item, PhoneOpCodes.NotFound, "That invoice is no longer in the books.");
            return;
        }

        if (invoice.Status is InvoiceStatus.Draft or InvoiceStatus.Cancelled or InvoiceStatus.WrittenOff)
        {
            Reject(batch, applied, item, PhoneOpCodes.Conflict, invoice.Status switch
            {
                InvoiceStatus.Draft => "That invoice is still a draft, so it can't take a payment yet.",
                InvoiceStatus.Cancelled => "That invoice was cancelled.",
                _ => "What that invoice owed was written off."
            });
            return;
        }

        if (d.Date == default)
        {
            Reject(batch, applied, item, PhoneOpCodes.Invalid, "The date is missing.");
            return;
        }

        if (!TryPaymentMethod(d.PaymentMethod, out var method))
        {
            Reject(batch, applied, item, PhoneOpCodes.Invalid, $"Argo Books doesn't know the payment method {d.PaymentMethod}.");
            return;
        }

        var currency = PaymentCurrency(invoice);
        var places = CurrencyInfo.GetByCode(currency).DecimalPlaces;
        if (d.Amount <= 0 || Math.Round(d.Amount, places, MidpointRounding.AwayFromZero) != d.Amount)
        {
            Reject(batch, applied, item, PhoneOpCodes.Invalid, "The amount must be above zero and in whole cents.");
            return;
        }

        // Money is paid in whole cents, so the balance is compared the way the desktop's payment form compares it.
        var owes = Math.Round(InvoiceTotalsService.Owes(invoice, _data.Payments), places, MidpointRounding.AwayFromZero);
        if (owes <= 0)
        {
            Reject(batch, applied, item, PhoneOpCodes.AlreadyPaid, "That invoice is already paid.");
            return;
        }

        // The same payment entered on the computer and on the phone would otherwise be counted twice.
        if (d.SeenPaymentIds is { } seen && _data.Payments.Any(p => p.InvoiceId == invoice.Id && p.PhoneUid == null && !seen.Contains(p.Id)))
        {
            Hold(batch, applied, item, PhoneOpCodes.PaymentRecorded, PaymentRecordedMessage);
            return;
        }

        // A paid invoice refuses the payment outright, so only an invoice that still owes is held for a change.
        if (InvoiceChanged(invoice, d.InvoiceRevision))
        {
            Hold(batch, applied, item, PhoneOpCodes.InvoiceChanged, InvoiceChangedMessage);
            return;
        }

        if (d.Amount > owes)
        {
            Reject(batch, applied, item, PhoneOpCodes.Overpayment,
                $"That's more than the invoice owes ({CurrencyInfo.FormatAmount(owes, currency)}).");
            return;
        }

        var date = ToDate(d.Date);
        Commit(batch, applied, item, phoneIds, savepoint =>
        {
            var now = _utcNow();
            var payment = new Payment
            {
                Id = new IdGenerator(_data).NextPaymentId(),
                InvoiceId = invoice.Id,
                CustomerId = invoice.CustomerId ?? string.Empty,
                Date = date,
                Amount = d.Amount,
                PaymentMethod = method,
                ReferenceNumber = NullIfBlank(d.Reference?.Trim()),
                Notes = d.Notes?.Trim() ?? string.Empty,
                CreatedAt = now,
                OriginalCurrency = currency,
                PhoneUid = opId
            };

            UsdConversion.Apply(_data, payment, _rateFor(currency, date));
            _data.Payments.Add(payment);
            savepoint.OnRollback(() => RecalculateInvoice(invoice));
            RecalculateInvoice(invoice);
            batch.TouchedInvoiceIds.Add(invoice.Id);

            return new PhoneOpResult
            {
                OpId = opId,
                Status = PhoneOpStatus.Booked,
                RecordKind = PhoneRecordKinds.Payment,
                RecordId = payment.Id,
                RecordLabel = invoice.InvoiceNumber,
                At = now
            };
        });
    }

    private void RecalculateInvoice(Invoice invoice)
    {
        InvoiceTotalsService.Recalculate(invoice, _data.Payments);
        InvoiceTotalsService.SyncLinkedRevenueStatus(invoice, _data.Revenues);
    }

    private string PaymentCurrency(Invoice invoice) =>
        string.IsNullOrEmpty(invoice.OriginalCurrency) ? CompanyCurrency : invoice.OriginalCurrency;

    #endregion

    #region invoice.create and invoice.remind

    private void CreateInvoice(PhoneApplyBatch batch, AppliedPhoneItem applied, OpenedPhoneItem item, InvoiceCreateData d,
        Dictionary<string, PhoneRecordRef> phoneIds)
    {
        var op = item.Op!;
        var savepoint = new CompanySavepoint(_data);
        var wasChanged = _data.ChangesMade;
        PhoneOpResult result;
        try
        {
            result = _invoices.Create(_data, op, d) ?? throw new InvalidOperationException("The invoice handler gave no result.");
        }
        catch (Exception ex)
        {
            batch.Errors.Add(ex);
            Rollback(batch, savepoint);
            Hold(batch, applied, item, PhoneOpCodes.Error, ErrorMessage);
            return;
        }

        // Nothing else runs while the handler books, so a change it marked is its own, and this sync saves it.
        if (!wasChanged && _data.ChangesMade)
            _data.MarkAsSaved();

        result.OpId = op.OpId;
        if (result.At == default)
            result.At = _utcNow();

        switch (result.Status)
        {
            case PhoneOpStatus.Booked:
                var invoice = result.RecordId == null ? null : _data.GetInvoice(result.RecordId);
                if (invoice != null)
                    invoice.PhoneUid ??= op.OpId;
                result.RecordKind ??= PhoneRecordKinds.Invoice;
                result.RecordLabel ??= invoice?.InvoiceNumber;
                if (d.Send && invoice != null)
                {
                    batch.Changed = true;
                    phoneIds[op.OpId] = new PhoneRecordRef(PhoneRecordKinds.Invoice, invoice.Id, invoice.InvoiceNumber);
                    QueueSend(batch, applied, item, invoice.Id, d.SendTo, d.Message, reminder: false, result);
                    return;
                }

                Book(batch, applied, item, result, phoneIds);
                return;
            case PhoneOpStatus.Rejected:
                Rollback(batch, savepoint);
                Reject(batch, applied, item, result);
                return;
            default:
                Rollback(batch, savepoint);
                Hold(batch, applied, item, result.Code ?? PhoneOpCodes.UnsupportedKind, result.Message ?? HeldPhoneInvoiceHandler.HeldMessage);
                return;
        }
    }

    private void RemindInvoice(PhoneApplyBatch batch, AppliedPhoneItem applied, OpenedPhoneItem item, InvoiceRemindData d)
    {
        var invoice = _data.GetInvoice(d.InvoiceId ?? string.Empty);
        if (invoice == null)
        {
            Reject(batch, applied, item, PhoneOpCodes.NotFound, "That invoice is no longer in the books.");
            return;
        }

        // A changed customer or total means the reminder the user asked for is not the one that would go now.
        if (InvoiceChanged(invoice, d.InvoiceRevision))
        {
            Hold(batch, applied, item, PhoneOpCodes.InvoiceChanged, InvoiceChangedMessage);
            return;
        }

        QueueSend(batch, applied, item, invoice.Id, d.SendTo, d.Message, reminder: true, booking: null);
    }

    private static void QueueSend(PhoneApplyBatch batch, AppliedPhoneItem applied, OpenedPhoneItem item, string invoiceId, string? sendTo,
        string? message, bool reminder, PhoneOpResult? booking)
    {
        applied.Outcome = PhoneItemOutcome.AwaitingSend;
        applied.Result = booking;
        batch.Sends.Add(new PendingPhoneSend(applied, item, invoiceId, sendTo, message, reminder, booking));
    }

    /// <summary>Records how an invoice email went, once it was sent after the save that holds the invoice.</summary>
    public void CompleteSend(PhoneApplyBatch batch, PendingPhoneSend send, PhoneOpResult? sent, Exception? error = null)
    {
        if (error != null)
            batch.Errors.Add(error);

        var item = send.Source;
        var applied = send.Item;
        if (sent == null || error != null)
        {
            sent = new PhoneOpResult
            {
                Status = PhoneOpStatus.Booked,
                Code = PhoneOpCodes.SendFailed,
                Message = "The invoice couldn't be emailed. Send it again from your phone."
            };
        }

        if (sent.Status == PhoneOpStatus.Held)
        {
            Hold(batch, applied, item, sent.Code ?? PhoneOpCodes.UnsupportedKind, sent.Message ?? HeldPhoneInvoiceHandler.HeldMessage);
            return;
        }

        var invoice = _data.GetInvoice(send.InvoiceId);
        var result = new PhoneOpResult
        {
            OpId = item.OpId!,
            // The invoice is in the books whatever the email did, so creating it counts as booked; a reminder that didn't go is refused, so the phone shows it failed.
            Status = !send.Reminder ? PhoneOpStatus.Booked
                : sent.Code is PhoneOpCodes.SendFailed or PhoneOpCodes.PortalNotSetUp ? PhoneOpStatus.Rejected : sent.Status,
            Code = sent.Code,
            Message = sent.Message ?? send.Booking?.Message,
            RecordKind = PhoneRecordKinds.Invoice,
            RecordId = send.InvoiceId,
            RecordLabel = sent.RecordLabel ?? send.Booking?.RecordLabel ?? invoice?.InvoiceNumber,
            At = _utcNow()
        };

        if (result.Status == PhoneOpStatus.Booked)
            Book(batch, applied, item, result, phoneIds: null);
        else
            Reject(batch, applied, item, result);
    }

    #endregion

    #region Outcomes

    private void Commit(PhoneApplyBatch batch, AppliedPhoneItem applied, OpenedPhoneItem item, Dictionary<string, PhoneRecordRef> phoneIds,
        Func<CompanySavepoint, PhoneOpResult> commit)
    {
        var savepoint = new CompanySavepoint(_data);
        PhoneOpResult result;
        try
        {
            result = commit(savepoint);
        }
        catch (Exception ex)
        {
            batch.Errors.Add(ex);
            Rollback(batch, savepoint);
            Hold(batch, applied, item, PhoneOpCodes.Error, ErrorMessage);
            return;
        }

        Book(batch, applied, item, result, phoneIds);
    }

    private static void Rollback(PhoneApplyBatch batch, CompanySavepoint savepoint)
    {
        try
        {
            savepoint.Rollback();
        }
        catch (Exception ex)
        {
            batch.Errors.Add(ex);
        }
    }

    private void Book(PhoneApplyBatch batch, AppliedPhoneItem applied, OpenedPhoneItem item, PhoneOpResult result,
        Dictionary<string, PhoneRecordRef>? phoneIds)
    {
        _data.PhoneSync.AppliedOpIds.Add(result.OpId);
        if (phoneIds != null && result.RecordKind != null && result.RecordId != null)
            phoneIds[result.OpId] = new PhoneRecordRef(result.RecordKind, result.RecordId, result.RecordLabel);
        RemoveHeld(item);
        // A record that carries its op id is found by the phone in the snapshot's lists, so its result can be trimmed sooner.
        var listed = result.RecordId != null && item.Payload is TransactionAddData or TripAddData or PaymentRecordData or InvoiceCreateData;
        Record(batch, applied, result, listed);
        applied.Outcome = PhoneItemOutcome.Booked;
    }

    private void Reject(PhoneApplyBatch batch, AppliedPhoneItem applied, OpenedPhoneItem item, string code, string message) =>
        Reject(batch, applied, item, new PhoneOpResult { OpId = item.OpId!, Status = PhoneOpStatus.Rejected, Code = code, Message = message, At = _utcNow() });

    private void Reject(PhoneApplyBatch batch, AppliedPhoneItem applied, OpenedPhoneItem item, PhoneOpResult result)
    {
        result.Status = PhoneOpStatus.Rejected;
        RemoveHeld(item);
        if (!string.IsNullOrEmpty(result.OpId))
            _data.PhoneSync.Rejected[result.OpId] = Copy(result);
        Record(batch, applied, result);
        applied.Outcome = PhoneItemOutcome.Rejected;
    }

    private void Hold(PhoneApplyBatch batch, AppliedPhoneItem applied, OpenedPhoneItem item, string code, string? message)
    {
        applied.Outcome = PhoneItemOutcome.Held;
        var now = _utcNow();
        var held = item.Held;
        if (held == null)
        {
            _data.PhoneSync.Held.Add(new HeldPhoneItem
            {
                ServerId = item.ServerId,
                Ciphertext = item.Ciphertext,
                OpId = item.OpId,
                Reason = code,
                Message = message,
                FirstSeenAt = now,
                Attempts = 1,
                OnServer = true
            });
            batch.Changed = true;
        }
        else
        {
            // Counting a retry is not worth a save on its own; it goes into the file with the next save.
            held.Attempts++;
            held.OpId ??= item.OpId;
            if (held.Reason == code && held.Message == message)
                return;
            held.Reason = code;
            held.Message = message;
            batch.Changed = true;
        }

        if (item.OpId != null)
            Record(batch, applied, new PhoneOpResult { OpId = item.OpId, Status = PhoneOpStatus.Held, Code = code, Message = message, At = now });
    }

    private void Duplicate(PhoneApplyBatch batch, AppliedPhoneItem applied, OpenedPhoneItem item)
    {
        applied.Outcome = PhoneItemOutcome.Duplicate;
        if (RemoveHeld(item))
            batch.Changed = true;
    }

    /// <summary>Counts an op as booked that is already in the books, such as one a stopped run saved before noting it, so the phone hears it was booked.</summary>
    private void AlreadyBooked(PhoneApplyBatch batch, AppliedPhoneItem applied, OpenedPhoneItem item, string opId, PhoneRecordRef? record)
    {
        if (_data.PhoneSync.AppliedOpIds.Add(opId))
            batch.Changed = true;
        if (!_data.PhoneSync.RecentResults.Any(r => r.OpId == opId && r.Status == PhoneOpStatus.Booked))
        {
            _data.PhoneSync.AddResult(record == null
                ? new PhoneOpResult { OpId = opId, Status = PhoneOpStatus.Booked, At = _utcNow() }
                : BookedResult(opId, record), _utcNow());
            batch.Changed = true;
        }

        Duplicate(batch, applied, item);
    }

    private PhoneOpResult BookedResult(string opId, PhoneRecordRef record) => new()
    {
        OpId = opId,
        Status = PhoneOpStatus.Booked,
        RecordKind = record.Kind,
        RecordId = record.Id,
        RecordLabel = record.Label,
        At = _utcNow()
    };

    private void Record(PhoneApplyBatch batch, AppliedPhoneItem applied, PhoneOpResult result, bool listed = false)
    {
        _data.PhoneSync.AddResult(result, _utcNow(), listed);
        applied.Result = result;
        batch.Changed = true;
    }

    private bool RemoveHeld(OpenedPhoneItem item) => item.Held != null && _data.PhoneSync.Held.Remove(item.Held);

    #endregion

    #region Held items

    /// <summary>Drops a held item for good at the user's word, telling the phone it was discarded.</summary>
    public static void Discard(CompanyData data, HeldPhoneItem held, DateTime nowUtc)
    {
        data.PhoneSync.Held.Remove(held);
        if (!string.IsNullOrEmpty(held.OpId))
        {
            var result = new PhoneOpResult
            {
                OpId = held.OpId,
                Status = PhoneOpStatus.Rejected,
                Code = held.Reason,
                Message = DiscardedMessage,
                At = nowUtc
            };
            data.PhoneSync.AddResult(result, nowUtc);
            data.PhoneSync.Rejected[held.OpId] = Copy(result);
        }
    }

    #endregion

    #region Lookups

    private sealed record PhoneRecordRef(string Kind, string Id, string? Label);

    /// <summary>Every record that came from the phone, by its phone id, so an op whose record is already in the books is never booked again.</summary>
    private Dictionary<string, PhoneRecordRef> PhoneIdIndex()
    {
        var index = new Dictionary<string, PhoneRecordRef>(StringComparer.Ordinal);
        void Add(string? phoneUid, string kind, string id, string? label)
        {
            if (!string.IsNullOrEmpty(phoneUid))
                index.TryAdd(phoneUid, new PhoneRecordRef(kind, id, label));
        }

        foreach (var invoice in _data.Invoices)
            Add(invoice.PhoneUid, PhoneRecordKinds.Invoice, invoice.Id, invoice.InvoiceNumber);
        foreach (var payment in _data.Payments)
            Add(payment.PhoneUid, PhoneRecordKinds.Payment, payment.Id, null);
        foreach (var expense in _data.Expenses)
            Add(expense.PhoneUid, PhoneRecordKinds.Expense, expense.Id, expense.Description);
        foreach (var revenue in _data.Revenues)
            Add(revenue.PhoneUid, PhoneRecordKinds.Revenue, revenue.Id, revenue.Description);
        foreach (var trip in _data.Trips)
            Add(trip.PhoneUid, PhoneRecordKinds.Trip, trip.Id, trip.WhereTo);
        foreach (var receipt in _data.Receipts)
            Add(receipt.PhoneUid, PhoneRecordKinds.Receipt, receipt.Id, null);
        return index;
    }

    private string CompanyCurrency => string.IsNullOrWhiteSpace(_data.Settings.Localization.Currency)
        ? "USD"
        : _data.Settings.Localization.Currency;

    private bool TryCurrency(string? code, out string currency)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            currency = CompanyCurrency;
            return true;
        }

        currency = code.Trim().ToUpperInvariant();
        return CurrencyInfo.All.ContainsKey(currency);
    }

    // Only a name counts, because a number would pick a method by its position, which can change.
    private static bool TryPaymentMethod(string? name, out PaymentMethod method)
    {
        var match = Enum.GetNames<PaymentMethod>().FirstOrDefault(n => string.Equals(n, name?.Trim(), StringComparison.OrdinalIgnoreCase));
        method = match == null ? default : Enum.Parse<PaymentMethod>(match);
        return match != null;
    }

    private static bool TryDecode(string? base64, out byte[]? bytes)
    {
        bytes = null;
        if (string.IsNullOrWhiteSpace(base64))
            return false;
        try
        {
            bytes = Convert.FromBase64String(base64);
            return bytes.Length > 0;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static bool SameName(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    private static DateTime ToDate(DateOnly date) => date.ToDateTime(TimeOnly.MinValue);

    private static string? NullIfBlank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    #endregion
}
