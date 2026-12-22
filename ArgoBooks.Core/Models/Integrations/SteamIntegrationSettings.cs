namespace ArgoBooks.Core.Models.Integrations;

/// <summary>Connection state for the user's Steamworks partner account, stored per company in the .argo file.</summary>
public class SteamIntegrationSettings
{
    /// <summary>The key of a Steamworks Financial API group, which can only read sales reports.</summary>
    [JsonPropertyName("apiKey")]
    public string? ApiKey { get; set; }

    /// <summary>True once a key has validated against Steam.</summary>
    [JsonPropertyName("connected")]
    public bool Connected { get; set; }

    /// <summary>The partner name Steam reports, or a generic label when it has no sales yet.</summary>
    [JsonPropertyName("accountLabel")]
    public string? AccountLabel { get; set; }

    /// <summary>Steam's watermark from the last sync, so the next one asks only for days that changed since.</summary>
    [JsonPropertyName("highwatermark")]
    public string? Highwatermark { get; set; }

    /// <summary>The first day of sales to bring in.</summary>
    [JsonPropertyName("importFrom")]
    public DateTime? ImportFrom { get; set; }

    /// <summary>Timestamp of the last successful sync.</summary>
    [JsonPropertyName("lastSyncTime")]
    public DateTime? LastSyncTime { get; set; }
}
