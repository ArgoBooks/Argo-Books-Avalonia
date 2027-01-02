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

    /// <summary>Batches undone while argorobots.com couldn't be reached, handed back on the next sync.</summary>
    [JsonPropertyName("unreleasedBatches")]
    public List<string> UnreleasedBatches { get; set; } = [];

    /// <summary>Keys of claims whose answer never arrived and whose import was rolled back, so the next sync hands back any batch they made.</summary>
    [JsonPropertyName("unansweredClaims")]
    public List<string> UnansweredClaims { get; set; } = [];

    /// <summary>What each order paid through Salla Payments left in the Salla balance after fees, until a payout to the bank carries it.</summary>
    [JsonPropertyName("balance")]
    public List<SallaBalanceEntry> Balance { get; set; } = [];

    /// <summary>Why the connection ended, when the merchant removed the app or Salla withdrew its access.</summary>
    [JsonPropertyName("endedReason")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EndedReason { get; set; }
}

/// <summary>One order's share of the Salla balance, in halalas, and the bank line of the payout that carried it once matched.</summary>
public class SallaBalanceEntry
{
    [JsonPropertyName("orderId")]
    public string OrderId { get; set; } = string.Empty;

    [JsonPropertyName("date")]
    public DateTime Date { get; set; }

    [JsonPropertyName("net")]
    public long Net { get; set; }

    [JsonPropertyName("paidOutLineId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PaidOutLineId { get; set; }
}
