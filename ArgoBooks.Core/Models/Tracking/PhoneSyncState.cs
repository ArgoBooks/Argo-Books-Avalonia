using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Core.Models.Tracking;

/// <summary>What this company file has done with the ops its phones sent, saved in the file as phoneSync.json.</summary>
public class PhoneSyncState
{
    public const int MaxRecentResults = 500;
    public const int RecentResultDays = 120;

    /// <summary>Every op booked into this file, never trimmed, so an op that arrives again is never booked twice.</summary>
    [JsonPropertyName("appliedOpIds")] public HashSet<string> AppliedOpIds { get; set; } = [];

    /// <summary>The latest results, newest last, which the snapshot sends back to the phone.</summary>
    [JsonPropertyName("recentResults")] public List<PhoneOpResult> RecentResults { get; set; } = [];

    /// <summary>Items from the phone this file couldn't book yet, kept until they book or the user discards them.</summary>
    [JsonPropertyName("held")] public List<HeldPhoneItem> Held { get; set; } = [];

    /// <summary>Adds a result in place of any earlier one for the same op, then keeps the newest 500 from the last 120 days.</summary>
    public void AddResult(PhoneOpResult result, DateTime nowUtc)
    {
        RecentResults.RemoveAll(r => r.OpId == result.OpId);
        RecentResults.Add(result);

        var cutoff = nowUtc.AddDays(-RecentResultDays);
        RecentResults.RemoveAll(r => r.At < cutoff);
        if (RecentResults.Count > MaxRecentResults)
            RecentResults.RemoveRange(0, RecentResults.Count - MaxRecentResults);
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
}
