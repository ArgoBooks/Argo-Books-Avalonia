using System.Text;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Tests.Mobile.V2;

/// <summary>Builds sealed phone ops and a company set up for sync, for the tests of how the desktop books them.</summary>
internal static class ApplyKit
{
    public const string Uid = "company-uid";

    public static readonly string Key = SyncCrypto.GenerateSyncKey();

    public static readonly DateTime Now = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    public static CompanyData Company(string currency = "USD")
    {
        var data = new CompanyData();
        data.Settings.Localization.Currency = currency;
        var sync = data.Settings.MobileSync;
        sync.Enabled = true;
        sync.CompanyUid = Uid;
        sync.SyncKeyBase64 = Key;
        return data;
    }

    public static PhoneOp Op<T>(string kind, T data) => PhoneOp.Create(kind, data, "device-1", "2.0.0", 0, null);

    public static string Seal(PhoneOp op, string? key = null, string companyUid = Uid) =>
        SyncEnvelope.Seal(SyncJson.Serialize(op), key ?? Key, new EnvelopeHeader(EnvelopeKinds.Op, op.OpId, companyUid, Gzip: false));

    /// <summary>Seals JSON as written, for an op a newer phone might send.</summary>
    public static string SealJson(string opId, string json) =>
        SyncEnvelope.Seal(Encoding.UTF8.GetBytes(json), Key, new EnvelopeHeader(EnvelopeKinds.Op, opId, Uid, Gzip: false));

    public static string SealCapture(CapturedTransaction capture) =>
        SyncCrypto.Encrypt(JsonSerializer.SerializeToUtf8Bytes(capture), Key);

    public static PulledPhoneItem Item(long serverId, PhoneOp op) => new(serverId, Seal(op));

    /// <summary>A rate of 1.25 USD for any currency other than USD.</summary>
    public static decimal? Rate(string currency, DateTime date) => currency == "USD" ? 1m : 1.25m;

    public static PhoneOpApplier Applier(CompanyData data, IPhoneInvoiceHandler? invoices = null, SalesTaxRulesService? rules = null) =>
        new(data, invoices ?? new HeldPhoneInvoiceHandler(), rules, Rate, () => Now);

    /// <summary>Opens and books the items the way a sync run does.</summary>
    public static PhoneApplyBatch Apply(CompanyData data, params PulledPhoneItem[] items) => Apply(Applier(data), items);

    public static PhoneApplyBatch Apply(PhoneOpApplier applier, params PulledPhoneItem[] items) =>
        applier.Apply(items.Select(i => PhoneOpApplier.Open(i, Key, Uid)).ToList());

    public static string Photo() => Convert.ToBase64String([0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4]);

    public static TransactionAddData Purchase(string supplier = "Office Depot") => new()
    {
        Date = new DateOnly(2026, 11, 20),
        CounterpartyName = supplier,
        Description = "Printer paper",
        Lines = [new PhoneLine { Description = "Printer paper", Quantity = 2, UnitPrice = 25.00m }],
        Subtotal = 50.00m,
        Tax = 4.00m,
        Total = 54.00m,
        PaymentMethod = "CreditCard",
        Source = PhoneOpSources.Scan,
        Receipt = new PhoneReceiptFile { FileName = "paper.jpg", MimeType = "image/jpeg", Base64 = Photo() }
    };
}

/// <summary>A sync server in memory: a queue, a snapshot, and a log of every call in order.</summary>
internal sealed class FakeSyncTransport : IPhoneSyncTransport
{
    public List<QueueItem> Queue { get; } = [];

    public List<string> Calls { get; } = [];

    public List<long> Acked { get; } = [];

    public List<string> Uploads { get; } = [];

    /// <summary>The most items one pull gives.</summary>
    public int BatchSize { get; set; } = 200;

    public SnapshotPeek Peek { get; set; } = new(false, false, null, null);

    public Task<SnapshotPeek> PeekSnapshotAsync(string companyUid, string? knownUpdatedAt, CancellationToken ct)
    {
        Calls.Add("peek");
        return Task.FromResult(Peek);
    }

    public Task<QueueBatch> PullBatchAsync(string companyUid, long afterId, CancellationToken ct)
    {
        Calls.Add($"pull:{afterId}");
        var after = Queue.Where(i => i.Id > afterId).OrderBy(i => i.Id).ToList();
        var batch = after.Take(BatchSize).ToList();
        return Task.FromResult(new QueueBatch(batch, after.Count - batch.Count));
    }

    public Task AckQueueAsync(string companyUid, IReadOnlyList<long> ids, CancellationToken ct)
    {
        Calls.Add("ack:" + string.Join(",", ids));
        Acked.AddRange(ids);
        Queue.RemoveAll(i => ids.Contains(i.Id));
        return Task.CompletedTask;
    }

    public Task<string?> UploadSnapshotAsync(string companyUid, string ciphertext, CancellationToken ct)
    {
        Calls.Add("upload");
        Uploads.Add(ciphertext);
        return Task.FromResult<string?>($"2026-12-01T12:00:{Uploads.Count:00}Z");
    }

    public void Push(long id, string ciphertext) => Queue.Add(new QueueItem { Id = id, Ciphertext = ciphertext });
}

/// <summary>The app around the sync loop, saving into nothing and logging each save into the transport's call log.</summary>
internal sealed class FakeSyncHost(CompanyData data, FakeSyncTransport transport) : IPhoneSyncHost
{
    public bool Current { get; set; } = true;

    public bool SaveWorks { get; set; } = true;

    public int Saves { get; private set; }

    public bool IsCurrent(CompanyData company) => Current && ReferenceEquals(company, data);

    public Task EnsureReceiptsLoadedAsync() => Task.CompletedTask;

    public Task<bool> SaveAsync(CompanyData company, CancellationToken ct)
    {
        transport.Calls.Add("save");
        if (!SaveWorks || company.ChangesMade)
            return Task.FromResult(false);
        Saves++;
        company.Settings.MobileSync.SyncRevision++;
        return Task.FromResult(true);
    }

    public Task<bool> SaveSettingsAsync(CompanyData company, CancellationToken ct) => Task.FromResult(SaveWorks);

    public void MarkChanged(CompanyData company) => company.MarkAsModified();

    public Task<decimal?> FetchRateAsync(string currency, DateTime date) => Task.FromResult(ApplyKit.Rate(currency, date));
}

/// <summary>Builds a bare snapshot stamped with the file's lineage and revision.</summary>
internal sealed class FakeSnapshotSource : IPhoneSnapshotSource
{
    public PhoneSnapshot Build(CompanyData data, PhoneSnapshotRequest request) => new()
    {
        LineageId = request.LineageId,
        Revision = request.Revision,
        AppliedOps = data.PhoneSync.RecentResults.ToList()
    };

    public string ContentHash(PhoneSnapshot snapshot) => $"{snapshot.Revision}:{snapshot.AppliedOps.Count}";

    public string Seal(PhoneSnapshot snapshot, string syncKeyBase64) =>
        SyncEnvelope.Seal(SyncJson.Serialize(snapshot), syncKeyBase64,
            new EnvelopeHeader(EnvelopeKinds.Snapshot, $"{snapshot.LineageId}:{snapshot.Revision}", ApplyKit.Uid, Gzip: false));
}
