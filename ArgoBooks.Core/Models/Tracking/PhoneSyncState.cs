using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Core.Models.Tracking;

/// <summary>What this company file has done with the ops its phones sent, saved in the file as phoneSync.json.</summary>
public class PhoneSyncState
{
    /// <summary>The most results kept for records the phone also finds by their phone id in the snapshot's lists.</summary>
    public const int MaxRecentResults = 500;

    /// <summary>The most results kept in all, for the outcomes the phone can learn only from the results.</summary>
    public const int MaxUnlistedResults = 5000;

    public const int RecentResultDays = 120;

    /// <summary>Every op booked into this file, never trimmed, so an op that arrives again is never booked twice.</summary>
    [JsonPropertyName("appliedOpIds")] public HashSet<string> AppliedOpIds { get; set; } = [];

    /// <summary>Every op the phone cancelled before it was booked, never trimmed, so a copy that arrives later is never booked.</summary>
    [JsonPropertyName("cancelledOpIds")] public HashSet<string> CancelledOpIds { get; set; } = [];

    /// <summary>Every earlier version of an item the user edited after sending, never trimmed, so a late copy is never booked over the edit.</summary>
    [JsonPropertyName("replacedOpIds")] public HashSet<string> ReplacedOpIds { get; set; } = [];

    /// <summary>Every op this file refused and why, never trimmed, so one that arrives again gets the same answer.</summary>
    [JsonPropertyName("rejected")] public Dictionary<string, PhoneOpResult> Rejected { get; set; } = [];

    /// <summary>The latest results, newest last, which the snapshot sends back to the phone.</summary>
    [JsonPropertyName("recentResults")] public List<PhoneOpResult> RecentResults { get; set; } = [];

    /// <summary>The results in <see cref="RecentResults"/> whose record carries the op's id in the snapshot's lists.</summary>
    [JsonPropertyName("listedOpIds")] public HashSet<string> ListedOpIds { get; set; } = [];

    /// <summary>Items from the phone this file couldn't book yet, kept until they book or the user discards them.</summary>
    [JsonPropertyName("held")] public List<HeldPhoneItem> Held { get; set; } = [];

    /// <summary>Adds a result in place of any earlier one, keeping 120 days: 500 for records the lists show, 5000 in all for the rest.</summary>
    public void AddResult(PhoneOpResult result, DateTime nowUtc, bool listed = false)
    {
        RecentResults.RemoveAll(r => r.OpId == result.OpId);
        RecentResults.Add(result);
        if (listed)
            ListedOpIds.Add(result.OpId);
        else
            ListedOpIds.Remove(result.OpId);

        var cutoff = nowUtc.AddDays(-RecentResultDays);
        RecentResults.RemoveAll(r => r.At < cutoff);

        var listedCount = RecentResults.Count(r => ListedOpIds.Contains(r.OpId));
        if (listedCount > MaxRecentResults)
        {
            var drop = listedCount - MaxRecentResults;
            RecentResults.RemoveAll(r => drop > 0 && ListedOpIds.Contains(r.OpId) && drop-- > 0);
        }

        if (RecentResults.Count > MaxUnlistedResults)
            RecentResults.RemoveRange(0, RecentResults.Count - MaxUnlistedResults);
        ListedOpIds.IntersectWith(RecentResults.Select(r => r.OpId));
    }
}

/// <summary>A queue item from the phone that this file couldn't book, kept whole so it can be booked after an update.</summary>
public class HeldPhoneItem
{
    /// <summary>The item's id in the server's queue.</summary>
    [JsonPropertyName("serverId")] public long ServerId { get; set; }

    /// <summary>The sealed item exactly as it arrived.</summary>
    [JsonPropertyName("ciphertext")] public string Ciphertext { get; set; } = string.Empty;

    /// <summary>The op's id when the item could be opened far enough to read it.</summary>
    [JsonPropertyName("opId")] public string? OpId { get; set; }

    /// <summary>One of <see cref="PhoneOpCodes"/>.</summary>
    [JsonPropertyName("reason")] public string Reason { get; set; } = string.Empty;

    /// <summary>What went wrong, in plain words for the user.</summary>
    [JsonPropertyName("message")] public string? Message { get; set; }

    /// <summary>When it was first held, in UTC.</summary>
    [JsonPropertyName("firstSeenAt")] public DateTime FirstSeenAt { get; set; }

    /// <summary>How many times booking it has been tried.</summary>
    [JsonPropertyName("attempts")] public int Attempts { get; set; }

    /// <summary>Whether the server keeps the item until it is settled; items held by older versions were deleted from it.</summary>
    [JsonPropertyName("onServer")] public bool OnServer { get; set; }
}
