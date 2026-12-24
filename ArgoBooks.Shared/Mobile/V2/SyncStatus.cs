namespace ArgoBooks.Shared.Mobile.V2;

// How fresh one company's books are on this phone and what stands in the way; every change publishes a new copy.
public sealed class SyncStatus
{
    // Books older than this are shown as stale.
    public static readonly TimeSpan StaleAfter = TimeSpan.FromDays(1);

    public static SyncStatus Empty { get; } = new();

    // The last request reached the server and the phone hasn't reported losing its connection since.
    public bool Online { get; init; }

    // A refresh is running now.
    public bool Refreshing { get; init; }

    // Items are being sent now.
    public bool Sending { get; init; }

    // When the phone last heard from the server about the books, in UTC by the phone's clock.
    public DateTime? LastRefreshAt { get; init; }

    // When the phone last tried, whether or not it got through, in UTC.
    public DateTime? LastAttemptAt { get; init; }

    // When the computer built the books shown, in UTC by the computer's clock.
    public DateTime? SnapshotGeneratedAt { get; init; }

    // When the books shown reached the server, in UTC on the phone's clock; the age the screen shows comes from this.
    public DateTime? BooksUpdatedAt { get; init; }

    // When the computer last sent the server a copy of the books, in UTC on the phone's clock.
    public DateTime? ComputerLastSeenAt { get; init; }

    // Items waiting on the server for the computer to take them, or null when not known.
    public int? ServerQueueCount { get; init; }

    // The computer sent books older than the ones shown, such as from an older copy of the file; the newer ones stay until the user accepts.
    public bool OlderCopy { get; init; }

    // When the computer built that older copy, in UTC by the computer's clock.
    public DateTime? OlderCopyGeneratedAt { get; init; }

    // The books now come from a different copy of the company file than before; shown until dismissed.
    public bool CopyReplaced { get; init; }

    // The computer removed this phone from the company; unsent items stay visible and pairing again sends them.
    public bool Revoked { get; init; }

    // The computer's books use a sync key this phone doesn't have; pairing again fixes it and unsent items wait until then.
    public bool NeedsPairing { get; init; }

    // The books need a newer version of Argo Books on this phone; the last copy it could read stays shown.
    public bool AppNeedsUpdate { get; init; }

    // Argo Books on the computer needs an update before it can take some or all of this phone's items.
    public bool ComputerNeedsUpdate { get; init; }

    // The kinds of item waiting because the computer doesn't take them yet.
    public IReadOnlyList<string> KindsNeedingUpdate { get; init; } = [];

    // The books shown are older than a day.
    public bool Stale { get; init; }

    // Paired, but no copy of the books has arrived yet.
    public bool WaitingForFirstSync { get; init; }

    // The server asked the phone to hold its sends until then, in UTC on the phone's clock; null when it may send.
    public DateTime? SendsHeldUntil { get; init; }

    // Items have waited on the server for days and the receiving copy hasn't collected them since, in plain words; null otherwise.
    public string? NotCollected { get; init; }

    // The latest problem in plain words, or null when there is none.
    public string? Problem { get; init; }

    // When this status was worked out, in UTC.
    public DateTime AsOf { get; init; }

    public bool IsStaleAt(DateTime nowUtc) => BooksUpdatedAt is { } updated && nowUtc - updated > StaleAfter;
}
