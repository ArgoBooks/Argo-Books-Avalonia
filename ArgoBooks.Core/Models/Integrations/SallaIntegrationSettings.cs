namespace ArgoBooks.Core.Models.Integrations;

/// <summary>Connection state for the merchant's Salla store, stored per company in the .argo file. Argo's server holds the store's Salla tokens; the file holds only its own connection token.</summary>
public class SallaIntegrationSettings
{
    [JsonPropertyName("connected")]
    public bool Connected { get; set; }

    /// <summary>Salla's number for the store, which its webhooks and API name it by.</summary>
    [JsonPropertyName("storeId")]
    public string? StoreId { get; set; }

    [JsonPropertyName("storeName")]
    public string? StoreName { get; set; }

    /// <summary>The store's address, such as nasaem.sa or salla.sa/nasaem.</summary>
    [JsonPropertyName("storeDomain")]
    public string? StoreDomain { get; set; }

    /// <summary>The token every call to Argo's server sends after pairing.</summary>
    [JsonPropertyName("connectionToken")]
    public string? ConnectionToken { get; set; }

    [JsonPropertyName("companyUid")]
    public string? CompanyUid { get; set; }

    /// <summary>The first day of orders the store offers, or null until it has one.</summary>
    [JsonPropertyName("importFrom")]
    public DateTime? ImportFrom { get; set; }

    [JsonPropertyName("lastSyncTime")]
    public DateTime? LastSyncTime { get; set; }

    /// <summary>Import batches this company has claimed, newest last, so an undo can release them on the server.</summary>
    [JsonPropertyName("importedBatches")]
    public List<string> ImportedBatches { get; set; } = [];

    /// <summary>Why the connection ended, when the merchant removed the app or Salla withdrew its access.</summary>
    [JsonPropertyName("endedReason")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EndedReason { get; set; }
}
