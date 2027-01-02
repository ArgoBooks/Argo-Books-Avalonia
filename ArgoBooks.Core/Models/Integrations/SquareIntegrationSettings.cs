namespace ArgoBooks.Core.Models.Integrations;

/// <summary>The seller's Square account, connected through Square's sign-in page, and what its sync brings into the books.</summary>
public class SquareIntegrationSettings
{
    /// <summary>True while argorobots.com holds a working Square authorization for this company.</summary>
    [JsonPropertyName("connected")]
    public bool Connected { get; set; }

    /// <summary>The business name on the Square account.</summary>
    [JsonPropertyName("merchantName")]
    public string? MerchantName { get; set; }

    /// <summary>The Square merchant id, such as ML5B6E2QX3Y4P.</summary>
    [JsonPropertyName("merchantId")]
    public string? MerchantId { get; set; }

    /// <summary>The currency the Square account takes payments in, such as CAD.</summary>
    [JsonPropertyName("currency")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Currency { get; set; }

    /// <summary>The token this company file sends to argorobots.com, which keeps the Square tokens itself.</summary>
    [JsonPropertyName("connectionToken")]
    public string? ConnectionToken { get; set; }

    /// <summary>The seller's Square locations, and whether each one's sales come in.</summary>
    [JsonPropertyName("locations")]
    public List<SquareLocationSetting> Locations { get; set; } = [];

    /// <summary>The first day of sales to bring in.</summary>
    [JsonPropertyName("importFrom")]
    public DateTime? ImportFrom { get; set; }

    [JsonPropertyName("lastSyncTime")]
    public DateTime? LastSyncTime { get; set; }

    /// <summary>The revenue category each day's sale goes to.</summary>
    [JsonPropertyName("salesCategoryId")]
    public string? SalesCategoryId { get; set; }

    /// <summary>The revenue category of the tips line on each day's sale.</summary>
    [JsonPropertyName("tipsCategoryId")]
    public string? TipsCategoryId { get; set; }

    /// <summary>The expense category of each day's card fees.</summary>
    [JsonPropertyName("feesCategoryId")]
    public string? FeesCategoryId { get; set; }

    /// <summary>Each Square tax, by its catalog id, and the company's tax code it is recorded under.</summary>
    [JsonPropertyName("taxCodes")]
    public List<SquareTaxSetting> TaxCodes { get; set; } = [];

    /// <summary>Square payouts that have been imported, so a bank statement's deposit is recognised instead of counted twice.</summary>
    [JsonPropertyName("importedPayouts")]
    public List<SquarePayoutRecord> ImportedPayouts { get; set; } = [];

    /// <summary>The days brought in lately, each with what Square sent for it, so a later sync can tell which days changed.</summary>
    [JsonPropertyName("importedDays")]
    public List<SquareImportedDay> ImportedDays { get; set; } = [];

    /// <summary>The most recent syncs, newest first, for the sync status list.</summary>
    [JsonPropertyName("syncHistory")]
    public List<FeedSyncRecord> SyncHistory { get; set; } = [];

    /// <summary>Why the connection ended (revoked, disconnected), or null while it is live.</summary>
    [JsonPropertyName("endedReason")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EndedReason { get; set; }

    [JsonPropertyName("endedAt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? EndedAt { get; set; }
}

public class SquareLocationSetting
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>The location's IANA time zone, which decides the day a sale belongs to.</summary>
    [JsonPropertyName("timezone")]
    public string? Timezone { get; set; }

    [JsonPropertyName("included")]
    public bool Included { get; set; } = true;
}

public class SquareTaxSetting
{
    [JsonPropertyName("squareTaxId")]
    public string SquareTaxId { get; set; } = string.Empty;

    /// <summary>The tax as the seller named it in Square, such as "GST".</summary>
    [JsonPropertyName("squareName")]
    public string SquareName { get; set; } = string.Empty;

    [JsonPropertyName("percentage")]
    public decimal Percentage { get; set; }

    [JsonPropertyName("taxCodeId")]
    public string? TaxCodeId { get; set; }
}

/// <summary>An imported Square payout, kept so a bank-statement import can recognise the deposit.</summary>
public class SquarePayoutRecord
{
    [JsonPropertyName("payoutId")]
    public string PayoutId { get; set; } = string.Empty;

    /// <summary>In the smallest unit of <see cref="Currency"/>.</summary>
    [JsonPropertyName("amountCents")]
    public long AmountCents { get; set; }

    [JsonPropertyName("currency")]
    public string? Currency { get; set; }

    /// <summary>The day Square says the money reaches the bank.</summary>
    [JsonPropertyName("arrivalDate")]
    public DateTime ArrivalDate { get; set; }
}

/// <summary>One location's day as a sync brought it in.</summary>
public class SquareImportedDay
{
    [JsonPropertyName("locationId")]
    public string LocationId { get; set; } = string.Empty;

    [JsonPropertyName("date")]
    public DateTime Date { get; set; }

    /// <summary>A short digest of the day's figures, which changes when a late order or a refund reaches Square.</summary>
    [JsonPropertyName("fingerprint")]
    public string Fingerprint { get; set; } = string.Empty;
}
