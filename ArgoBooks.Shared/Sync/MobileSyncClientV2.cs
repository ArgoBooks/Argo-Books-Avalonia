using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json;

namespace ArgoBooks.Shared.Sync;

// How the sync server answered one request, sorted by what the phone does about it.
public enum SyncAnswerKind
{
    // A 2xx whose JSON says success:true.
    Ok,

    // A 404; snapshot/get answers it with NO_SNAPSHOT before the computer's first upload.
    NotFound,

    // A 401 whose JSON says DEVICE_REVOKED.
    Revoked,

    // A 413: the body is over the server's limit.
    TooLarge,

    RateLimited,

    // Any other 4xx, a 401 without DEVICE_REVOKED included.
    Refused,

    ServerError,

    // A 2xx that isn't the JSON expected, such as a proxy page or a missing op_id echo.
    BadAnswer,

    // No answer at all: offline, timed out, no DNS, a broken connection.
    Unreachable
}

// One answer from the sync server; nothing but Ok counts as success.
public class SyncAnswer
{
    public required SyncAnswerKind Kind { get; init; }

    // The HTTP status, or 0 when nothing came back.
    public int HttpStatus { get; init; }

    public string? ErrorCode { get; init; }

    public string? Message { get; init; }

    // How long the server asked the phone to wait, from Retry-After.
    public TimeSpan? RetryAfter { get; init; }

    // The body size the server accepts, from a 413.
    public long? LimitBytes { get; init; }

    public bool IsOk => Kind == SyncAnswerKind.Ok;

    // The server itself answered, so the phone has a working connection.
    public bool Reached => Kind is not SyncAnswerKind.Unreachable;
}

public sealed class SnapshotAnswer : SyncAnswer
{
    // The server holds the copy the phone named in known_updated_at, so no ciphertext came back.
    public bool Unchanged { get; init; }

    public string? Ciphertext { get; init; }

    // updated_at exactly as the server wrote it, which is what known_updated_at sends back.
    public string? UpdatedAt { get; init; }

    public DateTime? UpdatedAtUtc { get; init; }

    public DateTime? ServerNowUtc { get; init; }

    // Items waiting on the server for the computer.
    public int? QueueCount { get; init; }

    // Whether the server said which copy of the company receives, which a server older than that never does.
    public bool ReceiverKnown { get; init; }

    // The receiving copy's file and computer, sealed with the sync key; null when no copy receives yet.
    public string? ReceiverLabel { get; init; }

    // When the receiving copy last collected items, in server time.
    public DateTime? ReceiverLastPullAtUtc { get; init; }

    public bool NoSnapshot => Kind == SyncAnswerKind.NotFound && ErrorCode == "NO_SNAPSHOT";
}

public sealed class PushAnswer : SyncAnswer
{
    public string? OpId { get; init; }
}

public sealed class PairAnswer : SyncAnswer
{
    public string DeviceToken { get; init; } = string.Empty;

    // The server's id for this phone, which the computer lists it under.
    public string? DeviceId { get; init; }

    public string CompanyUid { get; init; } = string.Empty;

    public string CompanyLabel { get; init; } = string.Empty;
}

public sealed class PairKeyAnswer : SyncAnswer
{
    // The computer hasn't sent the key yet.
    public bool Pending { get; init; }

    public string? EncryptedSyncKey { get; init; }
}

// The phone's side of the sync server, so the engine can be tested against an in-memory server.
public interface IMobileSyncTransport
{
    Task<SnapshotAnswer> GetSnapshotAsync(string deviceToken, string? knownUpdatedAt, CancellationToken ct);

    Task<PushAnswer> PushAsync(string deviceToken, string ciphertext, string opId, CancellationToken ct);

    Task<PairAnswer> RedeemAsync(string pairingToken, string deviceLabel, CancellationToken ct);

    Task<PairAnswer> ClaimAsync(string code, string phonePublicKeyBase64, string deviceLabel, CancellationToken ct);

    Task<PairKeyAnswer> FetchPairingKeyAsync(string deviceToken, CancellationToken ct);

    Task<SyncAnswerKind> UnpairDeviceAsync(string deviceToken, CancellationToken ct);
}

// The v2 phone client: every failure comes back as an answer to act on, never as success and never as an exception, except cancellation.
public sealed class MobileSyncClientV2 : IMobileSyncTransport
{
    public const string DeviceTokenHeader = "X-Sync-Device-Token";

    // A snapshot of a big company is a few megabytes, which a slow phone connection needs time for.
    public static readonly TimeSpan SnapshotTimeout = TimeSpan.FromSeconds(90);

    // An op with photos is uploaded, and a timeout after the server stored it only costs a harmless resend.
    public static readonly TimeSpan PushTimeout = TimeSpan.FromSeconds(120);

    public static readonly TimeSpan PairingTimeout = TimeSpan.FromSeconds(30);

    private readonly HttpClient _http;
    private readonly string _baseUrl;

    // Pass null for a client of its own; a shared client's Timeout must be longer than the ones above or it cuts uploads short.
    public MobileSyncClientV2(HttpClient? http, string baseUrl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseUrl);
        _http = http ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        _baseUrl = baseUrl.TrimEnd('/');
    }

    public async Task<SnapshotAnswer> GetSnapshotAsync(string deviceToken, string? knownUpdatedAt, CancellationToken ct)
    {
        var raw = await SendAsync("/snapshot/get", writer =>
        {
            if (!string.IsNullOrEmpty(knownUpdatedAt))
                writer.WriteString("known_updated_at", knownUpdatedAt);
        }, deviceToken, SnapshotTimeout, ct).ConfigureAwait(false);

        var kind = raw.Kind;
        string? ciphertext = null;
        var unchanged = false;
        if (kind == SyncAnswerKind.Ok)
        {
            unchanged = raw.Json.TryGetProperty("unchanged", out var u) && u.ValueKind == JsonValueKind.True;
            ciphertext = StringOf(raw.Json, "ciphertext");
            if (!unchanged && string.IsNullOrEmpty(ciphertext))
                kind = SyncAnswerKind.BadAnswer;
        }

        var updatedAt = StringOf(raw.Json, "updated_at");
        var receiver = default(JsonElement);
        var receiverKnown = raw.Json.ValueKind == JsonValueKind.Object && raw.Json.TryGetProperty("receiver", out receiver);
        var hasReceiver = receiverKnown && receiver.ValueKind == JsonValueKind.Object;
        return new SnapshotAnswer
        {
            ReceiverKnown = receiverKnown,
            ReceiverLabel = hasReceiver ? StringOf(receiver, "label") : null,
            ReceiverLastPullAtUtc = hasReceiver ? ParseUtc(StringOf(receiver, "last_pull_at")) : null,
            Kind = kind,
            HttpStatus = raw.Status,
            ErrorCode = raw.ErrorCode,
            Message = kind == SyncAnswerKind.BadAnswer && raw.Message == null ? "The server's answer had no books in it." : raw.Message,
            RetryAfter = raw.RetryAfter,
            Unchanged = kind == SyncAnswerKind.Ok && unchanged,
            Ciphertext = kind == SyncAnswerKind.Ok && !unchanged ? ciphertext : null,
            UpdatedAt = updatedAt,
            UpdatedAtUtc = ParseUtc(updatedAt),
            ServerNowUtc = ParseUtc(StringOf(raw.Json, "server_now")),
            QueueCount = IntOf(raw.Json, "queue_count")
        };
    }

    public async Task<PushAnswer> PushAsync(string deviceToken, string ciphertext, string opId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(ciphertext);
        ArgumentException.ThrowIfNullOrEmpty(opId);
        var raw = await SendAsync("/queue/push", writer =>
        {
            writer.WriteString("ciphertext", ciphertext);
            writer.WriteString("op_id", opId);
        }, deviceToken, PushTimeout, ct).ConfigureAwait(false);

        var echoed = StringOf(raw.Json, "op_id");
        var kind = raw.Kind;
        var message = raw.Message;
        // Only the server repeating this op's id proves it stored this op rather than answering something else.
        if (kind == SyncAnswerKind.Ok && !string.Equals(echoed, opId, StringComparison.Ordinal))
        {
            kind = SyncAnswerKind.BadAnswer;
            message = "The server didn't confirm it has this item.";
        }

        return new PushAnswer
        {
            Kind = kind,
            HttpStatus = raw.Status,
            ErrorCode = raw.ErrorCode,
            Message = message,
            RetryAfter = raw.RetryAfter,
            LimitBytes = raw.LimitBytes,
            OpId = echoed
        };
    }

    public async Task<PairAnswer> RedeemAsync(string pairingToken, string deviceLabel, CancellationToken ct)
    {
        var raw = await SendAsync("/pair/redeem", writer =>
        {
            writer.WriteString("pairing_token", pairingToken);
            writer.WriteString("device_label", deviceLabel);
        }, null, PairingTimeout, ct).ConfigureAwait(false);
        return ToPairAnswer(raw);
    }

    public async Task<PairAnswer> ClaimAsync(string code, string phonePublicKeyBase64, string deviceLabel, CancellationToken ct)
    {
        var raw = await SendAsync("/pair/claim", writer =>
        {
            writer.WriteString("code", code);
            writer.WriteString("phone_public_key", phonePublicKeyBase64);
            writer.WriteString("device_label", deviceLabel);
        }, null, PairingTimeout, ct).ConfigureAwait(false);
        return ToPairAnswer(raw);
    }

    public async Task<SyncAnswerKind> UnpairDeviceAsync(string deviceToken, CancellationToken ct)
    {
        var raw = await SendAsync("/devices/unpair", _ => { }, deviceToken, PairingTimeout, ct).ConfigureAwait(false);
        return raw.Kind;
    }

    public async Task<PairKeyAnswer> FetchPairingKeyAsync(string deviceToken, CancellationToken ct)
    {
        var raw = await SendAsync("/pair/key", _ => { }, deviceToken, PairingTimeout, ct).ConfigureAwait(false);
        var kind = raw.Kind;
        var pending = kind == SyncAnswerKind.Ok && raw.Json.TryGetProperty("pending", out var p) && p.ValueKind == JsonValueKind.True;
        var key = StringOf(raw.Json, "encrypted_sync_key");
        if (kind == SyncAnswerKind.Ok && !pending && string.IsNullOrEmpty(key))
            kind = SyncAnswerKind.BadAnswer;

        return new PairKeyAnswer
        {
            Kind = kind,
            HttpStatus = raw.Status,
            ErrorCode = raw.ErrorCode,
            Message = raw.Message,
            RetryAfter = raw.RetryAfter,
            Pending = pending,
            EncryptedSyncKey = kind == SyncAnswerKind.Ok && !pending ? key : null
        };
    }

    private static PairAnswer ToPairAnswer(RawAnswer raw)
    {
        var token = StringOf(raw.Json, "device_token");
        var kind = raw.Kind;
        if (kind == SyncAnswerKind.Ok && string.IsNullOrEmpty(token))
            kind = SyncAnswerKind.BadAnswer;

        string? deviceId = null;
        if (raw.Json.ValueKind == JsonValueKind.Object && raw.Json.TryGetProperty("device_id", out var id))
        {
            deviceId = id.ValueKind switch
            {
                JsonValueKind.Number => id.GetRawText(),
                JsonValueKind.String => id.GetString(),
                _ => null
            };
        }

        return new PairAnswer
        {
            Kind = kind,
            HttpStatus = raw.Status,
            ErrorCode = raw.ErrorCode,
            Message = raw.Message,
            RetryAfter = raw.RetryAfter,
            DeviceToken = token ?? string.Empty,
            DeviceId = deviceId,
            CompanyUid = StringOf(raw.Json, "company_uid") ?? string.Empty,
            CompanyLabel = StringOf(raw.Json, "company_label") ?? string.Empty
        };
    }

    private sealed record RawAnswer(SyncAnswerKind Kind, int Status, JsonElement Json, string? ErrorCode, string? Message,
        TimeSpan? RetryAfter, long? LimitBytes);

    private async Task<RawAnswer> SendAsync(string path, Action<Utf8JsonWriter> writeBody, string? deviceToken, TimeSpan timeout,
        CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, _baseUrl + "/api/sync" + path)
            {
                Content = JsonBody(writeBody)
            };
            if (deviceToken != null)
                request.Headers.TryAddWithoutValidation(DeviceTokenHeader, deviceToken);

            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, limit.Token).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false);
            return Classify(response, text);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return Unreachable("The server took too long to answer.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or SocketException)
        {
            return Unreachable("Can't reach the server right now.");
        }
    }

    private static RawAnswer Unreachable(string message) =>
        new(SyncAnswerKind.Unreachable, 0, default, null, message, null, null);

    private static ByteArrayContent JsonBody(Action<Utf8JsonWriter> writeBody)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writeBody(writer);
            writer.WriteEndObject();
        }

        var content = new ByteArrayContent(buffer.ToArray());
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        return content;
    }

    private static RawAnswer Classify(HttpResponseMessage response, string text)
    {
        var status = (int)response.StatusCode;
        var json = ParseObject(text);
        var code = StringOf(json, "errorCode");
        var message = StringOf(json, "message");
        var retryAfter = RetryAfterOf(response.Headers.RetryAfter);

        SyncAnswerKind kind;
        if (status is >= 200 and < 300)
        {
            kind = json.ValueKind == JsonValueKind.Object && json.TryGetProperty("success", out var success)
                && success.ValueKind == JsonValueKind.True
                ? SyncAnswerKind.Ok
                : SyncAnswerKind.BadAnswer;
            if (kind == SyncAnswerKind.BadAnswer)
                message = "The server sent an answer this app can't read.";
        }
        else
        {
            kind = status switch
            {
                401 when code == "DEVICE_REVOKED" => SyncAnswerKind.Revoked,
                404 => SyncAnswerKind.NotFound,
                413 => SyncAnswerKind.TooLarge,
                429 => SyncAnswerKind.RateLimited,
                >= 500 => SyncAnswerKind.ServerError,
                _ => SyncAnswerKind.Refused
            };
        }

        long? limitBytes = null;
        if (kind == SyncAnswerKind.TooLarge && json.ValueKind == JsonValueKind.Object
            && json.TryGetProperty("limit_bytes", out var limitValue) && limitValue.TryGetInt64(out var parsed))
            limitBytes = parsed;

        return new RawAnswer(kind, status, json, code, message, retryAfter, limitBytes);
    }

    private static JsonElement ParseObject(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return default;
        try
        {
            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.Clone() : default;
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private static TimeSpan? RetryAfterOf(RetryConditionHeaderValue? header)
    {
        if (header?.Delta is { } delta)
            return delta;
        if (header?.Date is { } date)
        {
            var wait = date - DateTimeOffset.UtcNow;
            return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
        }
        return null;
    }

    private static string? StringOf(JsonElement json, string name) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int? IntOf(JsonElement json, string name) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out var number)
            ? number
            : null;

    // The server writes UTC with a Z; a time without a zone is read as UTC too.
    internal static DateTime? ParseUtc(string? text) =>
        !string.IsNullOrWhiteSpace(text) && DateTime.TryParse(text, CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed)
            ? DateTime.SpecifyKind(parsed, DateTimeKind.Utc)
            : null;
}
