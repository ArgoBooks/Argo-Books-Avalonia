using System.Net;

namespace ArgoBooks.Core.Services.Sync;

public sealed class QueueItem { public long Id { get; set; } public string Ciphertext { get; set; } = string.Empty; }
public sealed class ServerDevice { public int Id { get; set; } public string DeviceLabel { get; set; } = string.Empty; public DateTime? LastSeenAt { get; set; } }

/// <summary>Result of <c>pair/create</c>: the long-lived pairing token used for follow-up calls, plus the short code shown to the user.</summary>
public sealed record PairingCreation(string Token, string ShortCode);

/// <summary>Result of <c>pair/status</c>: current pairing state and, once the phone has responded, its public key.</summary>
public sealed record PairingStatusResult(string Status, string? PhonePublicKey);

/// <summary>One batch from <c>queue/pull</c>, oldest first, and how many items are still queued after it.</summary>
public sealed record QueueBatch(IReadOnlyList<QueueItem> Items, long Remaining);

/// <summary>What <c>snapshot/peek</c> says about the snapshot the server holds; <see cref="Unchanged"/> means it is the one last uploaded from here.</summary>
public sealed record SnapshotPeek(bool Found, bool Unchanged, string? Ciphertext, string? UpdatedAt, ReceiverInfo? Receiver = null, long? LimitBytes = null);

/// <summary>A sync call the server refused or answered with something other than its JSON.</summary>
public sealed class SyncRequestException(string message, HttpStatusCode statusCode, string? errorCode, TimeSpan? retryAfter = null,
    ReceiverInfo? receiver = null, long? limitBytes = null)
    : HttpRequestException(message, null, statusCode)
{
    public const string NotReceiver = "NOT_RECEIVER";
    public const string ReceiverBusy = "RECEIVER_BUSY";

    /// <summary>The file that receives, when the server refused this one as NOT_RECEIVER or RECEIVER_BUSY.</summary>
    public ReceiverInfo? Receiver { get; } = receiver;

    /// <summary>The largest body the server takes, when it refused one as too large.</summary>
    public long? LimitBytes { get; } = limitBytes;

    /// <summary>The server's errorCode, such as RATE_LIMITED, or null when the answer wasn't the server's JSON.</summary>
    public string? ErrorCode { get; } = errorCode;

    /// <summary>How long the server asked to wait before trying again, when it said.</summary>
    public TimeSpan? RetryAfter { get; } = retryAfter;
}
