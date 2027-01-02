using System.Text.Json;
using System.Text.Json.Serialization;
using ArgoBooks.Shared.Sync;

namespace ArgoBooks.Shared.Mobile.V2.Storage;

// What became of the latest server copy named in known_updated_at, which decides whether it still stands after a restart.
internal enum KnownCopy
{
    // It is the copy shown, so it stands while the cache holds it.
    Shown,

    // It was set aside as an older copy, so it stands while the set-aside file exists.
    SetAside,

    // It couldn't be used, so it stands only for this app version and sync key.
    Unusable
}

// What the latest copy of the books said about the computer, whether it was shown or not.
internal sealed class ComputerInfo
{
    [JsonPropertyName("schema")] public int Schema { get; set; }
    [JsonPropertyName("desktopVersion")] public string? DesktopVersion { get; set; }
    [JsonPropertyName("opKinds")] public List<string> OpKinds { get; set; } = [];
    [JsonPropertyName("maxReceiptBytes")] public long MaxReceiptBytes { get; set; }
    [JsonPropertyName("invoiceSend")] public bool InvoiceSend { get; set; }
}

internal sealed class OlderCopyInfo
{
    [JsonPropertyName("lineageId")] public string LineageId { get; set; } = string.Empty;
    [JsonPropertyName("revision")] public long Revision { get; set; }
    [JsonPropertyName("generatedAt")] public DateTime GeneratedAt { get; set; }
}

// Everything a company's sync remembers between runs apart from the books and the items: small, plain and rewritten whole.
internal sealed class CompanySyncState
{
    [JsonPropertyName("v")] public int Version { get; set; } = 1;
    [JsonPropertyName("lastRefreshAt")] public DateTime? LastRefreshAt { get; set; }
    [JsonPropertyName("lastAttemptAt")] public DateTime? LastAttemptAt { get; set; }
    [JsonPropertyName("problem")] public string? Problem { get; set; }

    // The latest server row seen, in server time, whatever became of it.
    [JsonPropertyName("serverUpdatedAtUtc")] public DateTime? ServerUpdatedAtUtc { get; set; }

    // Server clock minus phone clock, so server times can be shown on the phone's clock.
    [JsonPropertyName("clockOffsetSeconds")] public double ClockOffsetSeconds { get; set; }

    [JsonPropertyName("queueCount")] public int? QueueCount { get; set; }

    // Whether the server said which copy of the company receives the phone's items.
    [JsonPropertyName("receiverKnown")] public bool ReceiverKnown { get; set; }

    // The computer the receiving copy is on, as its sealed label names it.
    [JsonPropertyName("receiverComputer")] public string? ReceiverComputer { get; set; }

    // When the receiving copy last collected items, in server time.
    [JsonPropertyName("receiverLastPullAtUtc")] public DateTime? ReceiverLastPullAtUtc { get; set; }

    [JsonPropertyName("knownUpdatedAt")] public string? KnownUpdatedAt { get; set; }
    [JsonPropertyName("knownCopy")] public KnownCopy KnownCopy { get; set; }
    [JsonPropertyName("knownAppVersion")] public string? KnownAppVersion { get; set; }
    [JsonPropertyName("knownKeyId")] public string? KnownKeyId { get; set; }

    // DEVICE_REVOKED answers in a row, one counted per run.
    [JsonPropertyName("revokedStrikes")] public int RevokedStrikes { get; set; }
    [JsonPropertyName("lastStrikeAt")] public DateTime? LastStrikeAt { get; set; }
    [JsonPropertyName("revoked")] public bool Revoked { get; set; }

    // The computer's books are sealed with a sync key this phone doesn't have, so only pairing again helps.
    [JsonPropertyName("keyMismatch")] public bool KeyMismatch { get; set; }

    // Why the latest copy from the server couldn't be shown, when it couldn't.
    [JsonPropertyName("latestCopyProblem")] public string? LatestCopyProblem { get; set; }

    [JsonPropertyName("computer")] public ComputerInfo? Computer { get; set; }

    // The server's latest copy came from a computer too old to sync with this app.
    [JsonPropertyName("computerTooOld")] public bool ComputerTooOld { get; set; }

    // The server's latest copy needs a newer version of this app.
    [JsonPropertyName("appTooOld")] public bool AppTooOld { get; set; }

    [JsonPropertyName("noSnapshotOnServer")] public bool NoSnapshotOnServer { get; set; }

    [JsonPropertyName("olderCopy")] public OlderCopyInfo? OlderCopy { get; set; }

    [JsonPropertyName("copyReplacedAt")] public DateTime? CopyReplacedAt { get; set; }

    // The body size the server last said it accepts.
    [JsonPropertyName("serverLimitBytes")] public long? ServerLimitBytes { get; set; }

    [JsonPropertyName("serverLimitAt")] public DateTime? ServerLimitAt { get; set; }

    public static CompanySyncState Load(string path)
    {
        var bytes = AtomicFile.ReadOrNull(path);
        if (bytes == null)
            return new CompanySyncState();
        try
        {
            return JsonSerializer.Deserialize<CompanySyncState>(bytes, SyncJson.Options) ?? new CompanySyncState();
        }
        catch (JsonException)
        {
            // Nothing here is the user's data, so a damaged file starts over and the next refresh fills it in.
            return new CompanySyncState();
        }
    }

    public void Save(string path) => AtomicFile.Write(path, JsonSerializer.SerializeToUtf8Bytes(this, SyncJson.Options));
}
