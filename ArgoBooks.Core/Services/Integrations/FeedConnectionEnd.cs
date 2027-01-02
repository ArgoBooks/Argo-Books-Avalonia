using ArgoBooks.Core.Models.Integrations;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>Ends a Square, Wise or Qonto connection in the company file when argorobots.com says the provider stopped sharing.</summary>
public static class FeedConnectionEnd
{
    /// <summary>How many syncs the status list keeps.</summary>
    public const int HistoryLimit = 50;

    /// <summary>Records the ending and returns its reason (revoked, expired or disconnected), or null when the error is not an ending.</summary>
    public static string? TryEnd(SquareIntegrationSettings square, Exception ex, DateTime now)
    {
        if (Reason(ex) is not { } reason)
            return null;

        square.ConnectionToken = null;
        square.Connected = false;
        Record(square.SyncHistory, now, reason);
        if (reason == "disconnected")
        {
            square.EndedReason = null;
            square.EndedAt = null;
        }
        else
        {
            square.EndedReason = reason;
            square.EndedAt = now;
        }
        return reason;
    }

    /// <summary>Records the ending of a bank connection and returns its reason, or null when the error is not an ending.</summary>
    public static string? TryEnd(BankFeedSettings feed, Exception ex, DateTime now)
    {
        if (Reason(ex) is not { } reason)
            return null;

        feed.ConnectionToken = null;
        feed.Connected = false;
        Record(feed.SyncHistory, now, reason);
        if (reason == "disconnected")
        {
            feed.EndedReason = null;
            feed.EndedAt = null;
        }
        else
        {
            feed.EndedReason = reason;
            feed.EndedAt = now;
        }
        return reason;
    }

    /// <summary>Adds a sync to the status list, dropping the oldest past <see cref="HistoryLimit"/>.</summary>
    public static void AddHistory(List<FeedSyncRecord> history, FeedSyncRecord record)
    {
        history.Add(record);
        if (history.Count > HistoryLimit)
            history.RemoveRange(0, history.Count - HistoryLimit);
    }

    private static void Record(List<FeedSyncRecord> history, DateTime now, string reason)
    {
        if (reason != "disconnected")
            AddHistory(history, new FeedSyncRecord { At = now, Outcome = "ended" });
    }

    private static string? Reason(Exception ex) => ex switch
    {
        FeedApiException { Code: "CONNECTION_ENDED", Reason: "revoked" or "expired" } e => e.Reason,
        FeedApiException { Code: "CONNECTION_ENDED" } => "disconnected",
        FeedApiException { Code: "INVALID_CONNECTION" } => "disconnected",
        _ => null
    };
}
