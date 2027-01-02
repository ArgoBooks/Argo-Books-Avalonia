using System.Globalization;
using System.Net;
using System.Text;

namespace ArgoBooks.Core.Services.Sync;

/// <summary>Talks to the phone sync server for the company file that owns the sync data.</summary>
public interface IPhoneSyncTransport
{
    /// <summary>The server's snapshot, with the receiving file and whether it is the one <paramref name="receiverKey"/> names.</summary>
    Task<SnapshotPeek> PeekSnapshotAsync(string companyUid, string? knownUpdatedAt, string? receiverKey, CancellationToken ct);

    Task<QueueBatch> PullBatchAsync(string companyUid, long afterId, PhoneReceiver? receiver, CancellationToken ct);

    Task AckQueueAsync(string companyUid, IReadOnlyList<long> ids, PhoneReceiver? receiver, CancellationToken ct);

    /// <summary>Stores the sealed snapshot and returns the server's updated_at for it.</summary>
    Task<string?> UploadSnapshotAsync(string companyUid, string ciphertext, PhoneReceiver? receiver, CancellationToken ct);

    /// <summary>Makes this file the one that receives and returns the one it replaced, if another did.</summary>
    Task<ReceiverInfo?> ClaimReceiverAsync(string companyUid, PhoneReceiver receiver, CancellationToken ct);
}

/// <summary>Calls the /api/sync owner endpoints, proving ownership with the company's owner secret and the license or device identity.</summary>
public class SyncService : IPhoneSyncTransport
{
    public const string OwnerHeader = "X-Sync-Owner";

    /// <summary>The most ids queue/ack takes in one call.</summary>
    public const int MaxAckIds = 500;

    private readonly string _base;
    private readonly HttpClient _http;

    public SyncService(HttpClient? http = null) : this(http, ApiConfig.BaseUrl)
    {
    }

    /// <summary>Talks to the sync server at <paramref name="baseUrl"/>, such as a local server in the end-to-end tests.</summary>
    internal SyncService(HttpClient? http, string baseUrl)
    {
        _http = http ?? new HttpClient();
        _base = baseUrl.TrimEnd('/') + "/api/sync";
    }

    /// <summary>The owner secret for a company uid, or for the open company when the uid is empty; null sends the license or device identity only.</summary>
    public Func<string, string?>? OwnerSecretFor { get; set; }

    /// <summary>Adds the license or device identity to a request; the end-to-end tests give each desktop one of its own.</summary>
    internal Action<HttpRequestMessage> AddLegacyIdentity { get; set; } = LicenseAuthHelper.AddAuthHeaders;

    private async Task<JsonElement> PostAsync(string path, object body, string? companyUid, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, _base + path)
        { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
        // The license or device identity goes too, because the server finds the company's older rows by it and moves them to the owner secret.
        AddLegacyIdentity(req);
        if (OwnerSecretFor?.Invoke(companyUid ?? string.Empty) is { Length: > 0 } secret)
            req.Headers.TryAddWithoutValidation(OwnerHeader, secret);

        using var resp = await _http.SendAsync(req, ct);
        var text = await resp.Content.ReadAsStringAsync(ct);

        var root = ParseJson(text);
        var refused = root is { ValueKind: JsonValueKind.Object } r && r.TryGetProperty("success", out var ok) && ok.ValueKind == JsonValueKind.False;
        if (!resp.IsSuccessStatusCode || root is not { ValueKind: JsonValueKind.Object } answer || refused)
        {
            string? code = null;
            ReceiverInfo? receiver = null;
            long? limit = null;
            var message = $"The sync server answered {(int)resp.StatusCode} for {path}.";
            if (root is { ValueKind: JsonValueKind.Object } error)
            {
                code = error.TryGetProperty("errorCode", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
                if (error.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String)
                    message = m.GetString() ?? message;
                receiver = ReceiverOf(error, "receiver");
                limit = error.TryGetProperty("limit_bytes", out var l) && l.TryGetInt64(out var bytes) ? bytes : null;
            }

            var statusCode = resp.IsSuccessStatusCode ? HttpStatusCode.BadGateway : resp.StatusCode;
            throw new SyncRequestException(message, statusCode, code, RetryAfterOf(resp), receiver, limit);
        }

        return answer;
    }

    // A hosting error page or a PHP warning comes back as HTML, which is an error rather than an answer.
    private static JsonElement? ParseJson(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static TimeSpan? RetryAfterOf(HttpResponseMessage resp)
    {
        var retry = resp.Headers.RetryAfter;
        if (retry?.Delta is { } delta)
            return delta;
        if (retry?.Date is { } date)
            return date - DateTimeOffset.UtcNow;
        return null;
    }

    public async Task<PairingCreation?> CreatePairingAsync(string companyUid, string companyLabel, CancellationToken ct, PhoneReceiver? receiver = null)
    {
        var r = await PostAsync("/pair/create", new { company_uid = companyUid, company_label = companyLabel, receiver_key = receiver?.Key, receiver_label = receiver?.SealedLabel },
            companyUid, ct);
        if (!r.TryGetProperty("pairing_token", out var t) || t.GetString() is not { } token)
            return null;
        var shortCode = r.TryGetProperty("short_code", out var sc) ? sc.GetString() ?? "" : "";
        return new PairingCreation(token, shortCode);
    }

    public async Task<PairingStatusResult?> GetPairingStatusAsync(string pairingToken, CancellationToken ct)
    {
        var r = await PostAsync("/pair/status", new { pairing_token = pairingToken }, null, ct);
        if (!r.TryGetProperty("status", out var s) || s.GetString() is not { } status)
            return null;
        var phonePublicKey = r.TryGetProperty("phone_public_key", out var pk) && pk.ValueKind == JsonValueKind.String
            ? pk.GetString()
            : null;
        return new PairingStatusResult(status, phonePublicKey);
    }

    public Task DeliverKeyAsync(string pairingToken, string encryptedSyncKey, CancellationToken ct)
        => PostAsync("/pair/deliver", new { pairing_token = pairingToken, encrypted_sync_key = encryptedSyncKey }, null, ct);

    public async Task<string?> UploadSnapshotAsync(string companyUid, string ciphertext, PhoneReceiver? receiver, CancellationToken ct)
    {
        var r = await PostAsync("/snapshot/put", new { company_uid = companyUid, ciphertext, receiver_key = receiver?.Key, receiver_label = receiver?.SealedLabel },
            companyUid, ct);
        return StringOf(r, "updated_at");
    }

    public async Task<SnapshotPeek> PeekSnapshotAsync(string companyUid, string? knownUpdatedAt, string? receiverKey, CancellationToken ct)
    {
        var r = await PostAsync("/snapshot/peek", new { company_uid = companyUid, known_updated_at = knownUpdatedAt, receiver_key = receiverKey }, companyUid, ct);
        var found = r.TryGetProperty("found", out var f) && f.ValueKind == JsonValueKind.True;
        var unchanged = r.TryGetProperty("unchanged", out var u) && u.ValueKind == JsonValueKind.True;
        var limit = r.TryGetProperty("snapshot_limit_bytes", out var l) && l.TryGetInt64(out var bytes) ? bytes : (long?)null;
        return new SnapshotPeek(found, unchanged, StringOf(r, "ciphertext"), StringOf(r, "updated_at"), ReceiverOf(r, "receiver"), limit);
    }

    public async Task<ReceiverInfo?> ClaimReceiverAsync(string companyUid, PhoneReceiver receiver, CancellationToken ct)
    {
        var r = await PostAsync("/receiver/claim", new { company_uid = companyUid, receiver_key = receiver.Key, receiver_label = receiver.SealedLabel },
            companyUid, ct);
        return ReceiverOf(r, "previous");
    }

    private static ReceiverInfo? ReceiverOf(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var r) || r.ValueKind != JsonValueKind.Object)
            return null;
        bool? you = r.TryGetProperty("you", out var y) && y.ValueKind is JsonValueKind.True or JsonValueKind.False ? y.GetBoolean() : null;
        return new ReceiverInfo(StringOf(r, "label"), UtcOf(r, "claimed_at"), UtcOf(r, "last_pull_at"), you);
    }

    private static DateTime? UtcOf(JsonElement element, string name) =>
        StringOf(element, name) is { } text && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var time)
            ? time
            : null;

    /// <summary>The oldest queued items after <paramref name="afterId"/>, which the server needs because nothing is acknowledged between pulls.</summary>
    public async Task<QueueBatch> PullBatchAsync(string companyUid, long afterId, PhoneReceiver? receiver, CancellationToken ct)
    {
        var r = await PostAsync("/queue/pull", new { company_uid = companyUid, after_id = afterId, receiver_key = receiver?.Key, receiver_label = receiver?.SealedLabel },
            companyUid, ct);
        var remaining = r.TryGetProperty("remaining", out var rem) && rem.TryGetInt64(out var count) ? count : 0;
        return new QueueBatch(ItemsOf(r), remaining);
    }

    public async Task<List<QueueItem>> PullQueueAsync(string companyUid, CancellationToken ct)
    {
        var r = await PostAsync("/queue/pull", new { company_uid = companyUid }, companyUid, ct);
        return ItemsOf(r);
    }

    private static List<QueueItem> ItemsOf(JsonElement r)
    {
        var list = new List<QueueItem>();
        if (r.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
            foreach (var it in items.EnumerateArray())
                list.Add(new QueueItem { Id = it.GetProperty("id").GetInt64(), Ciphertext = it.GetProperty("ciphertext").GetString() ?? "" });
        return list;
    }

    public async Task AckQueueAsync(string companyUid, IReadOnlyList<long> ids, PhoneReceiver? receiver, CancellationToken ct)
    {
        for (var start = 0; start < ids.Count; start += MaxAckIds)
        {
            var chunk = ids.Skip(start).Take(MaxAckIds).ToArray();
            await PostAsync("/queue/ack", new { company_uid = companyUid, ids = chunk, receiver_key = receiver?.Key, receiver_label = receiver?.SealedLabel },
                companyUid, ct);
        }
    }

    public async Task<List<ServerDevice>> ListDevicesAsync(string companyUid, CancellationToken ct)
    {
        var r = await PostAsync("/devices/list", new { company_uid = companyUid }, companyUid, ct);
        var list = new List<ServerDevice>();
        if (r.TryGetProperty("devices", out var d) && d.ValueKind == JsonValueKind.Array)
            foreach (var it in d.EnumerateArray())
                list.Add(new ServerDevice
                {
                    Id = it.GetProperty("id").GetInt32(),
                    DeviceLabel = it.GetProperty("device_label").GetString() ?? "",
                    LastSeenAt = LastSeenOf(it)
                });
        return list;
    }

    private static DateTime? LastSeenOf(JsonElement device)
    {
        if (StringOf(device, "last_seen_at_utc") is { } utc
            && DateTime.TryParse(utc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var seen))
            return seen.ToLocalTime();
        return StringOf(device, "last_seen_at") is { } legacy ? DateTime.Parse(legacy, CultureInfo.InvariantCulture) : null;
    }

    public Task RevokeDeviceAsync(string companyUid, int serverDeviceId, CancellationToken ct)
        => PostAsync("/devices/revoke", new { company_uid = companyUid, device_id = serverDeviceId }, companyUid, ct);

    private static string? StringOf(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
