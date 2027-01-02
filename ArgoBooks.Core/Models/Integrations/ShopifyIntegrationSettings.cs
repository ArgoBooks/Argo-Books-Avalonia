namespace ArgoBooks.Core.Models.Integrations;

/// <summary>Connection state for the merchant's Shopify store, stored per company in the .argo file.</summary>
public class ShopifyIntegrationSettings
{
    /// <summary>True while the connection token is good.</summary>
    [JsonPropertyName("connected")]
    public bool Connected { get; set; }

    /// <summary>The store's myshopify.com address, such as maple.myshopify.com.</summary>
    [JsonPropertyName("shopDomain")]
    public string? ShopDomain { get; set; }

    [JsonPropertyName("shopName")]
    public string? ShopName { get; set; }

    /// <summary>The store's own currency, which every amount Shopify sends is in.</summary>
    [JsonPropertyName("shopCurrency")]
    public string? ShopCurrency { get; set; }

    /// <summary>The store's IANA time zone, which decides the day and month an order belongs to.</summary>
    [JsonPropertyName("shopTimezone")]
    public string? ShopTimezone { get; set; }

    /// <summary>The sc_ token every call after pairing sends as its bearer.</summary>
    [JsonPropertyName("connectionToken")]
    public string? ConnectionToken { get; set; }

    /// <summary>The id this company file was paired under.</summary>
    [JsonPropertyName("companyUid")]
    public string? CompanyUid { get; set; }

    /// <summary>The first day of orders the store offers, or null until it has one.</summary>
    [JsonPropertyName("importFrom")]
    public DateTime? ImportFrom { get; set; }

    /// <summary>Timestamp of the last successful sync.</summary>
    [JsonPropertyName("lastSyncTime")]
    public DateTime? LastSyncTime { get; set; }

    /// <summary>Shopify payouts that have been imported, for deduplication during bank import.</summary>
    [JsonPropertyName("importedPayouts")]
    public List<ShopifyPayoutRecord> ImportedPayouts { get; set; } = new();

    /// <summary>Import batches this company has claimed, newest last, so an undo can release them on the server.</summary>
    [JsonPropertyName("importedBatches")]
    public List<string> ImportedBatches { get; set; } = new();

    /// <summary>Batches an undo took out of the books while the server could not be told, handed back on the next sync.</summary>
    [JsonPropertyName("unreleasedBatches")]
    public List<string> UnreleasedBatches { get; set; } = new();

    /// <summary>A claim whose answer never came back, sent again under its key on the next sync so the batch it may have made is released.</summary>
    [JsonPropertyName("pendingClaim")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ShopifyPendingClaim? PendingClaim { get; set; }

    /// <summary>The store's app plan handle as the server last reported it: free, premium or premium-payroll.</summary>
    [JsonPropertyName("plan")]
    public string? Plan { get; set; }

    /// <summary>Why the connection ended (replaced, disconnected or uninstalled), or null while it is live.</summary>
    [JsonPropertyName("endedReason")]
    public string? EndedReason { get; set; }
}
