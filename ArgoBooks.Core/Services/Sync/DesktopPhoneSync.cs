using System.Net;
using System.Security.Cryptography;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Core.Services.Sync;

/// <summary>What the sync loop needs from the app around it.</summary>
public interface IPhoneSyncHost
{
    /// <summary>Whether this company is still the one open.</summary>
    bool IsCurrent(CompanyData data);

    /// <summary>Finishes loading the receipts the open left for later, so every receipt is checked.</summary>
    Task EnsureReceiptsLoadedAsync();

    /// <summary>
    /// Under the save lock, and only while the company is open in <paramref name="receivingPath"/>, still receives and has no unsaved edits:
    /// runs <paramref name="book"/>, then writes the company to its file if that changed it. Null when <paramref name="book"/> never ran.
    /// </summary>
    Task<bool?> BookAndSaveAsync(CompanyData data, string receivingPath, Func<bool> book, CancellationToken ct);

    /// <summary>Where the company's file is, or null when it has none yet.</summary>
    PhoneReceiverPlace? ReceiverPlace(CompanyData data);

    /// <summary>Writes only the company's settings to its file.</summary>
    Task<bool> SaveSettingsAsync(CompanyData data, CancellationToken ct);

    /// <summary>Marks the company changed, so closing asks to save what the sync added.</summary>
    void MarkChanged(CompanyData data);

    Task<decimal?> FetchRateAsync(string currency, DateTime date);
}

/// <summary>Builds and seals the snapshot the phone reads.</summary>
public interface IPhoneSnapshotSource
{
    /// <summary>Builds the snapshot from the company as it is now, on the thread that owns the company.</summary>
    PhoneSnapshot Build(CompanyData data, PhoneSnapshotRequest request);

    /// <summary>A hash of what the snapshot shows, leaving out when it was built.</summary>
    string ContentHash(PhoneSnapshot snapshot);

    /// <summary>Serializes, gzips and seals the snapshot, off the UI thread.</summary>
    string Seal(PhoneSnapshot snapshot, string syncKeyBase64);
}

/// <summary>The file's sync identity and the op kinds it books, for the snapshot; a compact one lists only this year's history.</summary>
public sealed record PhoneSnapshotRequest(string CompanyUid, string LineageId, long Revision, IReadOnlyList<string> OpKinds, bool Compact = false)
{
    public int HistoryYears => Compact ? 0 : SnapshotBuilderV2.FullHistoryYears;
}

public sealed class PhoneSyncOptions
{
    /// <summary>Whether to try the held items again, as on the first run after the company opens.</summary>
    public bool RetryHeld { get; init; }
}

public enum PhoneSyncStop
{
    /// <summary>The run went to the end.</summary>
    None,

    /// <summary>Another run was going.</summary>
    Busy,

    NotConfigured,

    /// <summary>This file stopped receiving during the run, as after a Save As.</summary>
    NotReceiving,

    /// <summary>No file receives phone items yet, so the user chooses one.</summary>
    NoReceiver,

    /// <summary>Another copy of the company receives what the phones send; <see cref="PhoneSyncRun.Receiver"/> says which.</summary>
    NotReceiver,

    /// <summary>The file has edits the user hasn't saved, so it takes nothing from the phone until it is saved.</summary>
    UnsavedChanges,

    /// <summary>The company has no file yet.</summary>
    NoFile,

    /// <summary>The phone last synced with a newer save of this file, so this copy takes nothing.</summary>
    OlderCopy,

    /// <summary>Another company opened during the run.</summary>
    CompanyChanged,

    /// <summary>The server couldn't be reached or refused, before anything was booked.</summary>
    Failed
}

/// <summary>What one sync run did.</summary>
public sealed class PhoneSyncRun
{
    public PhoneSyncStop Stopped { get; internal set; }

    /// <summary>The revision of the newer save the phone last synced with, when this copy is older.</summary>
    public long? ServerRevision { get; internal set; }

    /// <summary>The copy that receives phone items, when it isn't this one and its label could be read.</summary>
    public PhoneReceiverLabel? Receiver { get; internal set; }

    /// <summary>Whether a file elsewhere received phone items, as the server said, though its label couldn't be read.</summary>
    public bool OtherReceiver { get; internal set; }

    /// <summary>Whether the receiving file is on this computer and isn't at its path now, as after a move or rename.</summary>
    public bool ReceiverMissingHere { get; internal set; }

    /// <summary>Why the phone's copy of the books couldn't be updated, when the upload failed.</summary>
    public Exception? UploadError { get; internal set; }

    public PhoneApplyBatch? Batch { get; internal set; }

    /// <summary>Whether what the phone sent reached the company file.</summary>
    public bool Saved { get; internal set; }

    public bool Uploaded { get; internal set; }

    public List<long> Acknowledged { get; } = [];

    public List<Exception> Errors { get; } = [];
}

/// <summary>One sync with the phone: guard against an older copy, pull, book, save, acknowledge, send, upload.</summary>
public sealed class DesktopPhoneSync(
    IPhoneSyncTransport transport,
    IPhoneSyncHost host,
    Func<IPhoneInvoiceHandler> invoices,
    Func<IPhoneSnapshotSource?> snapshots,
    SalesTaxRulesService? rules = null,
    PhoneIdentityStore? identities = null)
{
    public const int MaxBatches = 10;

    private readonly Dictionary<string, (string UpdatedAt, string? Lineage, long Revision)> _serverSnapshot = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Lineage, long Revision, DateOnly Day)> _uploaded = new(StringComparer.Ordinal);
    private CompanyData? _settlingIdentity;
    private int _running;

    /// <summary>Whether the company's owner secret is still on its way into the file, so it must not be sent yet.</summary>
    public bool IsSettlingIdentity(CompanyData data) => ReferenceEquals(_settlingIdentity, data);

    /// <summary>The op kinds this desktop books, which the snapshot tells the phone.</summary>
    public IReadOnlyList<string> OpKinds() => invoices() is HeldPhoneInvoiceHandler
        ? PhoneOpKinds.All.Where(k => k is not (PhoneOpKinds.InvoiceCreate or PhoneOpKinds.InvoiceRemind)).ToList()
        : PhoneOpKinds.All;

    public async Task<PhoneSyncRun> RunAsync(CompanyData data, PhoneSyncOptions options, CancellationToken ct = default)
    {
        var run = new PhoneSyncRun();
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
        {
            run.Stopped = PhoneSyncStop.Busy;
            return run;
        }

        try
        {
            await RunCoreAsync(run, data, options, ct);
        }
        catch (Exception ex)
        {
            run.Errors.Add(ex);
            if (run.Stopped == PhoneSyncStop.None && run.Batch == null)
                run.Stopped = PhoneSyncStop.Failed;
        }
        finally
        {
            Interlocked.Exchange(ref _running, 0);
        }

        return run;
    }

    private async Task RunCoreAsync(PhoneSyncRun run, CompanyData data, PhoneSyncOptions options, CancellationToken ct)
    {
        var sync = data.Settings.MobileSync;
        if (!sync.IsConfigured)
        {
            run.Stopped = PhoneSyncStop.NotConfigured;
            return;
        }

        var companyUid = sync.CompanyUid!;
        var syncKey = sync.SyncKeyBase64!;

        if (host.ReceiverPlace(data) is not { } place)
        {
            run.Stopped = PhoneSyncStop.NoFile;
            return;
        }

        await EnsureIdentityAsync(run, data, ct);
        if (Changed(run, data))
            return;

        var receiver = PhoneReceiver.For(place, sync.LineageId, syncKey, companyUid);
        var server = await PeekServerSnapshotAsync(data, companyUid, syncKey, receiver.Key, ct);
        if (Changed(run, data))
            return;

        // The server says on every run which file receives; the file's own setting only remembers the last answer.
        if (server.Receiver is not { You: true })
        {
            sync.ReceiveOnThisCopy = false;
            if (server.Receiver is { } other)
            {
                Describe(run, other, syncKey, companyUid);
                run.ReceiverMissingHere = MissingHere(run.Receiver, place);
                run.Stopped = PhoneSyncStop.NotReceiver;
            }
            else
                run.Stopped = PhoneSyncStop.NoReceiver;
            return;
        }
        sync.ReceiveOnThisCopy = true;

        if (server.NewerRevision != null)
        {
            run.Stopped = PhoneSyncStop.OlderCopy;
            run.ServerRevision = server.NewerRevision;
            return;
        }

        // Phone items are booked only into a saved file, so none sits in memory where Save As or a close without saving could put it in the wrong file.
        if (data.ChangesMade)
        {
            run.Stopped = PhoneSyncStop.UnsavedChanges;
            return;
        }

        List<PulledPhoneItem> pulled;
        try
        {
            pulled = await PullAllAsync(companyUid, receiver, ct);
        }
        catch (SyncRequestException ex) when (ex.ErrorCode == SyncRequestException.NotReceiver)
        {
            if (ex.Receiver != null)
                Describe(run, ex.Receiver, syncKey, companyUid);
            run.Stopped = PhoneSyncStop.NotReceiver;
            return;
        }

        if (Changed(run, data))
            return;

        // A held item stays on the server until it is settled, so a file that takes over receiving gets it; here it comes back on every pull and is tried only with the other held items.
        var heldHere = data.PhoneSync.Held.Select(h => h.ServerId).ToHashSet();
        var waiting = pulled.Select(p => p.ServerId).ToHashSet();
        pulled = pulled.Where(p => !heldHere.Contains(p.ServerId)).ToList();

        // A held item gone from the server was settled by the file that received it meanwhile, so booking it here would book it twice.
        var held = options.RetryHeld ? data.PhoneSync.Held.Where(h => !h.OnServer || waiting.Contains(h.ServerId)).ToList() : [];
        var saved = false;
        if (pulled.Count > 0 || held.Count > 0)
        {
            // Opening a v1 capture stretches the key for a long time, so it runs off the UI thread.
            var opened = await Task.Run(() => held.Select(h => PhoneOpApplier.Reopen(h, syncKey, companyUid))
                .Concat(pulled.Select(p => PhoneOpApplier.Open(p, syncKey, companyUid)))
                .ToList(), ct);
            if (Changed(run, data))
                return;

            await host.EnsureReceiptsLoadedAsync();
            if (Changed(run, data))
                return;

            var rates = new Dictionary<(string, DateTime), decimal?>();
            var applier = new PhoneOpApplier(data, invoices(), rules,
                (currency, date) => rates.TryGetValue((currency, date), out var rate) && rate != null ? rate : UsdConversion.CachedRate(currency, date));
            foreach (var (currency, date) in applier.RatesNeeded(opened))
                rates[(currency, date)] = await host.FetchRateAsync(currency, date);
            if (Changed(run, data))
                return;

            PhoneApplyBatch? batch = null;
            bool? written;
            try
            {
                written = await host.BookAndSaveAsync(data, place.FilePath, () =>
                {
                    batch = applier.Apply(opened);
                    return batch.Changed;
                }, ct);
            }
            catch (Exception ex)
            {
                run.Errors.Add(ex);
                written = batch == null ? null : false;
            }

            if (batch == null)
            {
                // The file moved, stopped receiving or took an edit while the items were being opened, so nothing was booked or acknowledged.
                if (!Changed(run, data))
                    run.Stopped = data.ChangesMade ? PhoneSyncStop.UnsavedChanges : PhoneSyncStop.NotReceiving;
                return;
            }

            run.Batch = batch;
            run.Errors.AddRange(batch.Errors);
            saved = written == true;
            run.Saved |= saved;
            // Left in memory, what the phone sent goes out with the user's next save, so the file must read as changed.
            if (batch.Changed && !saved && host.IsCurrent(data))
                host.MarkChanged(data);

            // An acknowledged item is deleted from the server, so it waits until the file holds what became of it.
            var settled = saved || !data.ChangesMade;
            if (settled && StillReceives(data, receiver))
                await AcknowledgeAsync(run, companyUid, receiver, batch.Items, ct);

            if (batch.Sends.Count > 0 && settled && StillReceives(data, receiver))
                saved |= await SendInvoicesAsync(run, data, companyUid, receiver, place, applier, batch, ct);
        }

        if (Changed(run, data))
            return;

        // A phone sends nothing until it reads a snapshot, so one the server lost or can't give a phone on sync v2 is replaced at once.
        if (StillReceives(data, receiver))
            await UploadAsync(run, data, companyUid, syncKey, receiver, server.LimitBytes, force: saved || server.Unreadable, ct);
        if (run.Errors.Count == 0)
            sync.LastSyncTime = DateTime.UtcNow;
    }

    private bool Changed(PhoneSyncRun run, CompanyData data)
    {
        if (host.IsCurrent(data))
            return false;
        run.Stopped = PhoneSyncStop.CompanyChanged;
        return true;
    }

    /// <summary>Whether the company is still open in the file the run started in, and that file still receives.</summary>
    private bool StillReceives(CompanyData data, PhoneReceiver receiver) =>
        host.IsCurrent(data) && data.Settings.MobileSync.ReceiveOnThisCopy
        && host.ReceiverPlace(data) is { } place && PhoneReceiver.KeyFor(place) == receiver.Key;

    private static void Describe(PhoneSyncRun run, ReceiverInfo other, string syncKey, string companyUid)
    {
        run.Receiver = PhoneReceiverLabel.Open(other.SealedLabel, syncKey, companyUid);
        run.OtherReceiver = true;
    }

    /// <summary>Whether the receiving file was opened by this Argo Books and isn't at its path now; only the user can say whether this file is it.</summary>
    private static bool MissingHere(PhoneReceiverLabel? label, PhoneReceiverPlace place)
    {
        if (label == null || label.InstallHash != PhoneReceiver.InstallHash(place.InstallId) || string.IsNullOrEmpty(label.Path))
            return false;
        try
        {
            return !File.Exists(label.Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Makes this file the one that receives phone items, at the user's word, and lets it take items the phone last saw from a newer save.</summary>
    public async Task<ReceiverInfo?> ClaimAsync(CompanyData data, CancellationToken ct = default)
    {
        var sync = data.Settings.MobileSync;
        if (!sync.IsConfigured || host.ReceiverPlace(data) is not { } place)
            return null;
        var companyUid = sync.CompanyUid!;
        var syncKey = sync.SyncKeyBase64!;
        if (await SettledReceiverAsync(data, place, ct) is null)
            throw new InvalidOperationException("The company's phone sync identity isn't saved yet.");
        var server = await PeekServerSnapshotAsync(data, companyUid, syncKey, null, ct);
        var previous = await transport.ClaimReceiverAsync(companyUid, PhoneReceiver.For(place, sync.LineageId, syncKey, companyUid), ct);
        if (server.NewerRevision is { } newer)
            TakeOver(data, newer);
        sync.ReceiveOnThisCopy = true;
        return previous;
    }

    /// <summary>Keeps a file that received phone items receiving them after the app itself renamed it, since the server knows the file by its path; false when the file didn't receive.</summary>
    public async Task<bool> FollowRenameAsync(CompanyData data, CancellationToken ct = default)
    {
        if (!data.Settings.MobileSync.IsConfigured || !data.Settings.MobileSync.ReceiveOnThisCopy)
            return false;
        await ClaimAsync(data, ct);
        return true;
    }

    /// <summary>What a pairing made from this file sends so the file receives when no other file does, or null when the file's identity isn't saved yet.</summary>
    public async Task<PhoneReceiver?> PairingReceiverAsync(CompanyData data, CancellationToken ct = default) =>
        data.Settings.MobileSync.IsConfigured && host.ReceiverPlace(data) is { } place ? await SettledReceiverAsync(data, place, ct) : null;

    // A receiver recorded under the license or device identity would stay behind when the server moves the company to its owner secret.
    private async Task<PhoneReceiver?> SettledReceiverAsync(CompanyData data, PhoneReceiverPlace place, CancellationToken ct)
    {
        var sync = data.Settings.MobileSync;
        await EnsureIdentityAsync(new PhoneSyncRun(), data, ct);
        if (string.IsNullOrEmpty(sync.OwnerSecretBase64) || string.IsNullOrEmpty(sync.LineageId))
            return null;
        return PhoneReceiver.For(place, sync.LineageId, sync.SyncKeyBase64!, sync.CompanyUid!);
    }

    /// <summary>Makes this copy the one the phone syncs with, after the user chose to receive phone items here.</summary>
    public static void TakeOver(CompanyData data, long serverRevision)
    {
        var sync = data.Settings.MobileSync;
        sync.SyncRevision = Math.Max(sync.SyncRevision, serverRevision + 1);
        sync.ReceiveOnThisCopy = true;
    }
    #region Identity

    // The secret is made only in a clean file and saved at once, so the server never learns a secret the file could lose.
    private async Task EnsureIdentityAsync(PhoneSyncRun run, CompanyData data, CancellationToken ct)
    {
        var sync = data.Settings.MobileSync;
        if (!string.IsNullOrEmpty(sync.OwnerSecretBase64) && !string.IsNullOrEmpty(sync.LineageId))
        {
            await RememberAsync(run, sync);
            return;
        }
        if (data.ChangesMade)
            return;

        var (secret, lineage) = (sync.OwnerSecretBase64, sync.LineageId);
        // A copy saved before sync v2 takes the identity this computer already used for the company, so its phones stay with it.
        var known = string.IsNullOrEmpty(secret) && string.IsNullOrEmpty(lineage) ? await RecallAsync(run, sync) : null;
        if (data.ChangesMade || !host.IsCurrent(data))
            return;
        sync.OwnerSecretBase64 ??= known?.Secret ?? Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        sync.LineageId ??= known?.Lineage ?? Guid.NewGuid().ToString("N");
        _settlingIdentity = data;
        var saved = false;
        try
        {
            saved = await host.SaveSettingsAsync(data, ct);
        }
        catch (Exception ex)
        {
            run.Errors.Add(ex);
        }
        finally
        {
            _settlingIdentity = null;
        }

        if (!saved)
        {
            sync.OwnerSecretBase64 = secret;
            sync.LineageId = lineage;
            return;
        }

        await RememberAsync(run, sync);
    }

    // The stored identity is sealed with a key stretched over 600,000 rounds, so opening or sealing it runs off the UI thread.
    private async Task<(string Secret, string Lineage)?> RecallAsync(PhoneSyncRun run, MobileSyncSettings sync)
    {
        if (identities is not { } store)
            return null;
        var (companyUid, syncKey) = (sync.CompanyUid!, sync.SyncKeyBase64!);
        try
        {
            return await Task.Run(() => store.Recall(companyUid, syncKey));
        }
        catch (Exception ex)
        {
            run.Errors.Add(ex);
            return null;
        }
    }

    private async Task RememberAsync(PhoneSyncRun run, MobileSyncSettings sync)
    {
        if (identities is not { } store)
            return;
        var (companyUid, syncKey, secret, lineage) = (sync.CompanyUid!, sync.SyncKeyBase64!, sync.OwnerSecretBase64!, sync.LineageId!);
        try
        {
            await Task.Run(() => store.Remember(companyUid, syncKey, secret, lineage));
        }
        catch (Exception ex)
        {
            run.Errors.Add(ex);
        }
    }

    #endregion

    #region Receiver and old-copy guard

    /// <summary>What the server holds: a newer save of this same file the phone last synced with, whether a phone on sync v2 can read it, the file that receives, and the size limit.</summary>
    private sealed record ServerState(long? NewerRevision, bool Unreadable, ReceiverInfo? Receiver, long? LimitBytes, bool Unchanged);

    private async Task<ServerState> PeekServerSnapshotAsync(CompanyData data, string companyUid, string syncKey, string? receiverKey, CancellationToken ct)
    {
        var sync = data.Settings.MobileSync;

        // The server's snapshot is asked about by the time it was last seen, so one that hasn't changed isn't downloaded again every run.
        // A server without peek answers 404, which fails the run, since without it nothing says which copy receives.
        var known = _serverSnapshot.TryGetValue(companyUid, out var seen) ? seen : default((string UpdatedAt, string? Lineage, long Revision)?);
        var peek = await transport.PeekSnapshotAsync(companyUid, known?.UpdatedAt, receiverKey, ct);

        if (peek.Unchanged && known is { } same)
            return Seen(same.Lineage, same.Revision, unchanged: true);

        _serverSnapshot.Remove(companyUid);
        if (!peek.Found)
            return new ServerState(null, true, peek.Receiver, peek.LimitBytes, false);
        if (peek.Unchanged || string.IsNullOrEmpty(peek.Ciphertext))
            return new ServerState(null, false, peek.Receiver, peek.LimitBytes, false);

        var stamp = await Task.Run(() => ReadStamp(peek.Ciphertext, syncKey, companyUid), ct);
        if (peek.UpdatedAt != null)
            _serverSnapshot[companyUid] = (peek.UpdatedAt, stamp?.Lineage, stamp?.Revision ?? 0);
        return Seen(stamp?.Lineage, stamp?.Revision ?? 0, unchanged: false);

        ServerState Seen(string? lineage, long revision, bool unchanged) => new(
            !string.IsNullOrEmpty(sync.LineageId) && lineage == sync.LineageId && revision > sync.SyncRevision ? revision : null,
            lineage == null, peek.Receiver, peek.LimitBytes, unchanged);
    }

    private static (string Lineage, long Revision)? ReadStamp(string ciphertext, string syncKey, string companyUid)
    {
        // A v1 snapshot carries no lineage to compare.
        if (!SyncEnvelope.IsV2(ciphertext))
            return null;
        try
        {
            var json = SyncEnvelope.Open(ciphertext, syncKey, new EnvelopeExpectation(EnvelopeKinds.Snapshot, companyUid));
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("lineageId", out var lineage) && lineage.ValueKind == JsonValueKind.String
                && root.TryGetProperty("revision", out var revision) && revision.TryGetInt64(out var number))
                return (lineage.GetString()!, number);
            return null;
        }
        catch (Exception ex) when (ex is EnvelopeException or JsonException or ArgumentException)
        {
            return null;
        }
    }

    #endregion

    #region Pull and acknowledge

    private async Task<List<PulledPhoneItem>> PullAllAsync(string companyUid, PhoneReceiver receiver, CancellationToken ct)
    {
        var items = new List<PulledPhoneItem>();
        var seen = new HashSet<long>();
        long afterId = 0;
        for (var i = 0; i < MaxBatches; i++)
        {
            var batch = await transport.PullBatchAsync(companyUid, afterId, receiver, ct);
            var fresh = batch.Items.Where(item => seen.Add(item.Id)).ToList();
            items.AddRange(fresh.Select(item => new PulledPhoneItem(item.Id, item.Ciphertext)));
            // A server that ignores after_id sends the same items again, which ends the pull rather than looping.
            if (fresh.Count == 0 || batch.Remaining <= 0)
                break;
            afterId = Math.Max(afterId, fresh.Max(item => item.Id));
        }

        return items;
    }

    private async Task AcknowledgeAsync(PhoneSyncRun run, string companyUid, PhoneReceiver receiver, IEnumerable<AppliedPhoneItem> items, CancellationToken ct)
    {
        var ids = items.Where(i => i.CanAcknowledge).Select(i => i.ServerId).Where(id => !run.Acknowledged.Contains(id)).Distinct().ToList();
        if (ids.Count == 0)
            return;

        try
        {
            await transport.AckQueueAsync(companyUid, ids, receiver, ct);
            run.Acknowledged.AddRange(ids);
        }
        catch (Exception ex)
        {
            run.Errors.Add(ex);
        }
    }

    #endregion

    #region Invoice emails

    private async Task<bool> SendInvoicesAsync(PhoneSyncRun run, CompanyData data, string companyUid, PhoneReceiver receiver, PhoneReceiverPlace place,
        PhoneOpApplier applier, PhoneApplyBatch batch, CancellationToken ct)
    {
        var handler = invoices();
        var sent = new List<AppliedPhoneItem>();
        var faultsBefore = batch.Errors.Count;
        foreach (var send in batch.Sends)
        {
            if (!StillReceives(data, receiver))
                break;

            PhoneOpResult? result = null;
            Exception? error = null;
            try
            {
                result = await handler.SendAsync(data, send.InvoiceId, send.SendTo, send.Message, send.Reminder, ct, send.EmailKey, ShownTo(send));
            }
            catch (Exception ex)
            {
                error = ex;
            }

            if (!host.IsCurrent(data))
                break;
            applier.CompleteSend(batch, send, result, error);
            sent.Add(send.Item);
        }

        run.Errors.AddRange(batch.Errors.Skip(faultsBefore));
        if (sent.Count == 0)
            return false;

        bool saved;
        try
        {
            saved = await host.BookAndSaveAsync(data, place.FilePath, () => true, ct) == true;
        }
        catch (Exception ex)
        {
            run.Errors.Add(ex);
            saved = false;
        }

        if (!saved && host.IsCurrent(data))
            host.MarkChanged(data);
        run.Saved |= saved;
        if ((saved || !data.ChangesMade) && StillReceives(data, receiver))
            await AcknowledgeAsync(run, companyUid, receiver, sent, ct);
        return saved;
    }

    private static string? ShownTo(PendingPhoneSend send) => send.Source.Payload switch
    {
        InvoiceCreateData create => create.ShownTo,
        InvoiceRemindData remind => remind.ShownTo,
        _ => null
    };

    #endregion

    #region Snapshot

    private async Task UploadAsync(PhoneSyncRun run, CompanyData data, string companyUid, string syncKey, PhoneReceiver receiver, long? limitBytes,
        bool force, CancellationToken ct)
    {
        var source = snapshots();
        var sync = data.Settings.MobileSync;
        // Only a clean file is uploaded, so the phone never shows edits the user may still discard.
        if (source == null || data.ChangesMade || string.IsNullOrEmpty(sync.LineageId))
            return;

        var today = DateOnly.FromDateTime(DateTime.Now);
        if (!force && _uploaded.TryGetValue(companyUid, out var last)
            && last.Lineage == sync.LineageId && last.Revision == sync.SyncRevision && last.Day == today)
            return;

        // The snapshot lists the receipts, which are read in the background after the company opens.
        try
        {
            await host.EnsureReceiptsLoadedAsync();
        }
        catch (Exception ex)
        {
            Failed(ex);
            return;
        }

        var stamp = (sync.LineageId, sync.SyncRevision, today);
        var compact = false;
        while (true)
        {
            if (!host.IsCurrent(data) || data.ChangesMade)
                return;

            PhoneSnapshot snapshot;
            string hash;
            try
            {
                snapshot = source.Build(data, new PhoneSnapshotRequest(companyUid, sync.LineageId, sync.SyncRevision, OpKinds(), compact));
                hash = source.ContentHash(snapshot);
            }
            catch (Exception ex)
            {
                Failed(ex);
                return;
            }

            if (!force && !compact && hash == sync.LastUploadedSnapshotHash)
            {
                _uploaded[companyUid] = stamp;
                return;
            }

            try
            {
                var ciphertext = await Task.Run(() => source.Seal(snapshot, syncKey), ct);
                if (!host.IsCurrent(data))
                    return;
                // The sealed text goes as JSON, so a few hundred bytes of the limit are the request around it.
                if (limitBytes is { } limit && ciphertext.Length + 1024 > limit)
                    throw new SyncRequestException($"The phone's copy of the books is {ciphertext.Length / 1024 / 1024} MB, over the server's limit of {limit / 1024 / 1024} MB.",
                        HttpStatusCode.RequestEntityTooLarge, "PAYLOAD_TOO_LARGE", limitBytes: limit);

                var updatedAt = await transport.UploadSnapshotAsync(companyUid, ciphertext, receiver, ct);
                sync.LastUploadedSnapshotHash = hash;
                _uploaded[companyUid] = stamp;
                if (updatedAt != null)
                    _serverSnapshot[companyUid] = (updatedAt, stamp.LineageId, stamp.SyncRevision);
                else
                    _serverSnapshot.Remove(companyUid);
                run.Uploaded = true;
                return;
            }
            catch (SyncRequestException ex) when (ex.StatusCode == HttpStatusCode.RequestEntityTooLarge && !compact)
            {
                // Too large: the lists go back to the start of this year only, which keeps every open and owing item.
                compact = true;
                limitBytes = ex.LimitBytes ?? limitBytes;
            }
            catch (SyncRequestException ex) when (ex.ErrorCode == SyncRequestException.NotReceiver)
            {
                // Another file took over receiving, or the server dropped the receiver once no phone was left; neither is a failed upload.
                if (ex.Receiver != null)
                {
                    Describe(run, ex.Receiver, syncKey, companyUid);
                    run.Stopped = PhoneSyncStop.NotReceiver;
                }
                return;
            }
            catch (Exception ex)
            {
                Failed(ex);
                return;
            }
        }

        void Failed(Exception ex)
        {
            run.Errors.Add(ex);
            run.UploadError = ex;
        }
    }

    #endregion
}
