using System.Net;
using System.Security.Cryptography;
using ArgoBooks.Core.Data;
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

    /// <summary>Writes the whole company to its file, only while it is open, has a file and has no unsaved edits.</summary>
    Task<bool> SaveAsync(CompanyData data, CancellationToken ct);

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

/// <summary>The file's sync identity and the op kinds it books, for the snapshot.</summary>
public sealed record PhoneSnapshotRequest(string CompanyUid, string LineageId, long Revision, IReadOnlyList<string> OpKinds);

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

    /// <summary>The user set this copy not to receive from the phone.</summary>
    NotReceiving,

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
    SalesTaxRulesService? rules = null)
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

        if (!sync.ReceiveOnThisCopy)
        {
            run.Stopped = PhoneSyncStop.NotReceiving;
            return;
        }

        var companyUid = sync.CompanyUid!;
        var syncKey = sync.SyncKeyBase64!;

        await EnsureIdentityAsync(run, data, ct);
        if (Changed(run, data))
            return;

        var (newerRevision, unreadableOnServer) = await PeekServerSnapshotAsync(data, companyUid, syncKey, ct);
        if (Changed(run, data))
            return;
        if (newerRevision != null)
        {
            run.Stopped = PhoneSyncStop.OlderCopy;
            run.ServerRevision = newerRevision;
            return;
        }

        var pulled = await PullAllAsync(companyUid, ct);
        if (Changed(run, data))
            return;

        var held = options.RetryHeld ? data.PhoneSync.Held.ToList() : [];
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

            var batch = applier.Apply(opened);
            run.Batch = batch;
            run.Errors.AddRange(batch.Errors);

            saved = await SaveAsync(run, data, batch.Changed, ct);

            // An acknowledged item is deleted from the server, so it waits until the file holds what became of it.
            var settled = saved || !data.ChangesMade;
            if (settled && host.IsCurrent(data))
                await AcknowledgeAsync(run, companyUid, batch.Items, ct);

            if (batch.Sends.Count > 0 && settled && host.IsCurrent(data))
                saved |= await SendInvoicesAsync(run, data, companyUid, applier, batch, ct);
        }

        if (Changed(run, data))
            return;

        // A phone sends nothing until it reads a snapshot, so one the server lost or can't give a phone on sync v2 is replaced at once.
        await UploadAsync(run, data, companyUid, syncKey, force: saved || unreadableOnServer, ct);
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
            return;
        if (data.ChangesMade)
            return;

        var (secret, lineage) = (sync.OwnerSecretBase64, sync.LineageId);
        sync.OwnerSecretBase64 ??= Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        sync.LineageId ??= Guid.NewGuid().ToString("N");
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
        }
    }

    #endregion

    #region Old-copy guard

    /// <summary>The revision of a newer save of this same file that the phone last synced with, and whether the server holds no snapshot a phone on sync v2 can read.</summary>
    private async Task<(long? NewerRevision, bool Unreadable)> PeekServerSnapshotAsync(CompanyData data, string companyUid, string syncKey,
        CancellationToken ct)
    {
        var sync = data.Settings.MobileSync;
        if (string.IsNullOrEmpty(sync.LineageId))
            return (null, false);

        // The server's snapshot is asked about by the time it was last seen, so one that hasn't changed isn't downloaded again every run.
        var known = _serverSnapshot.TryGetValue(companyUid, out var seen) ? seen : default((string UpdatedAt, string? Lineage, long Revision)?);
        SnapshotPeek peek;
        try
        {
            peek = await transport.PeekSnapshotAsync(companyUid, known?.UpdatedAt, ct);
        }
        catch (SyncRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            // A server without peek can't say which copy the phone saw, so the run goes ahead without the check.
            return (null, false);
        }

        if (peek.Unchanged && known is { } same)
            return Seen(same.Lineage, same.Revision);

        _serverSnapshot.Remove(companyUid);
        if (!peek.Found)
            return (null, true);
        if (peek.Unchanged || string.IsNullOrEmpty(peek.Ciphertext))
            return (null, false);

        var stamp = await Task.Run(() => ReadStamp(peek.Ciphertext, syncKey, companyUid), ct);
        if (peek.UpdatedAt != null)
            _serverSnapshot[companyUid] = (peek.UpdatedAt, stamp?.Lineage, stamp?.Revision ?? 0);
        return Seen(stamp?.Lineage, stamp?.Revision ?? 0);

        (long? NewerRevision, bool Unreadable) Seen(string? lineage, long revision) =>
            (lineage == sync.LineageId && revision > sync.SyncRevision ? (long?)revision : null, lineage == null);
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

    #region Pull, save and acknowledge

    private async Task<List<PulledPhoneItem>> PullAllAsync(string companyUid, CancellationToken ct)
    {
        var items = new List<PulledPhoneItem>();
        var seen = new HashSet<long>();
        long afterId = 0;
        for (var i = 0; i < MaxBatches; i++)
        {
            var batch = await transport.PullBatchAsync(companyUid, afterId, ct);
            var fresh = batch.Items.Where(item => seen.Add(item.Id)).ToList();
            items.AddRange(fresh.Select(item => new PulledPhoneItem(item.Id, item.Ciphertext)));
            // A server that ignores after_id sends the same items again, which ends the pull rather than looping.
            if (fresh.Count == 0 || batch.Remaining <= 0)
                break;
            afterId = Math.Max(afterId, fresh.Max(item => item.Id));
        }

        return items;
    }

    private async Task<bool> SaveAsync(PhoneSyncRun run, CompanyData data, bool changed, CancellationToken ct)
    {
        if (!changed)
            return false;

        var saved = false;
        if (!data.ChangesMade && host.IsCurrent(data))
        {
            try
            {
                saved = await host.SaveAsync(data, ct);
            }
            catch (Exception ex)
            {
                run.Errors.Add(ex);
            }
        }

        // Left in memory, what the phone sent goes out with the user's next save, so the file must read as changed.
        if (!saved && host.IsCurrent(data))
            host.MarkChanged(data);
        run.Saved |= saved;
        return saved;
    }

    private async Task AcknowledgeAsync(PhoneSyncRun run, string companyUid, IEnumerable<AppliedPhoneItem> items, CancellationToken ct)
    {
        var ids = items.Where(i => i.CanAcknowledge).Select(i => i.ServerId).Where(id => !run.Acknowledged.Contains(id)).Distinct().ToList();
        if (ids.Count == 0)
            return;

        try
        {
            await transport.AckQueueAsync(companyUid, ids, ct);
            run.Acknowledged.AddRange(ids);
        }
        catch (Exception ex)
        {
            run.Errors.Add(ex);
        }
    }

    #endregion

    #region Invoice emails

    private async Task<bool> SendInvoicesAsync(PhoneSyncRun run, CompanyData data, string companyUid, PhoneOpApplier applier,
        PhoneApplyBatch batch, CancellationToken ct)
    {
        var handler = invoices();
        var sent = new List<AppliedPhoneItem>();
        var faultsBefore = batch.Errors.Count;
        foreach (var send in batch.Sends)
        {
            if (!host.IsCurrent(data))
                break;

            PhoneOpResult? result = null;
            Exception? error = null;
            try
            {
                result = await handler.SendAsync(data, send.InvoiceId, send.SendTo, send.Message, send.Reminder, ct);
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

        var saved = await SaveAsync(run, data, changed: true, ct);
        if ((saved || !data.ChangesMade) && host.IsCurrent(data))
            await AcknowledgeAsync(run, companyUid, sent, ct);
        return saved;
    }

    #endregion

    #region Snapshot

    private async Task UploadAsync(PhoneSyncRun run, CompanyData data, string companyUid, string syncKey, bool force, CancellationToken ct)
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

        PhoneSnapshot snapshot;
        string hash;
        try
        {
            // The snapshot lists the receipts, which are read in the background after the company opens.
            await host.EnsureReceiptsLoadedAsync();
            if (!host.IsCurrent(data) || data.ChangesMade)
                return;
            snapshot = source.Build(data, new PhoneSnapshotRequest(companyUid, sync.LineageId, sync.SyncRevision, OpKinds()));
            hash = source.ContentHash(snapshot);
        }
        catch (Exception ex)
        {
            run.Errors.Add(ex);
            return;
        }

        var stamp = (sync.LineageId, sync.SyncRevision, today);
        if (!force && hash == sync.LastUploadedSnapshotHash)
        {
            _uploaded[companyUid] = stamp;
            return;
        }

        try
        {
            var ciphertext = await Task.Run(() => source.Seal(snapshot, syncKey), ct);
            if (!host.IsCurrent(data))
                return;
            var updatedAt = await transport.UploadSnapshotAsync(companyUid, ciphertext, ct);
            sync.LastUploadedSnapshotHash = hash;
            _uploaded[companyUid] = stamp;
            if (updatedAt != null)
                _serverSnapshot[companyUid] = (updatedAt, stamp.LineageId, stamp.SyncRevision);
            else
                _serverSnapshot.Remove(companyUid);
            run.Uploaded = true;
        }
        catch (Exception ex)
        {
            run.Errors.Add(ex);
        }
    }

    #endregion
}
