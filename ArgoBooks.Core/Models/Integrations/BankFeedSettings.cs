namespace ArgoBooks.Core.Models.Integrations;

/// <summary>A bank connected through its own sign-in page (Wise or Qonto), whose accounts come into Bank Matching as bank lines.</summary>
public class BankFeedSettings
{
    /// <summary>True while argorobots.com holds a working authorization for this company.</summary>
    [JsonPropertyName("connected")]
    public bool Connected { get; set; }

    /// <summary>The business the bank shows the accounts under: a Wise business profile or a Qonto organization.</summary>
    [JsonPropertyName("holderName")]
    public string? HolderName { get; set; }

    [JsonPropertyName("holderId")]
    public string? HolderId { get; set; }

    /// <summary>The token this company file sends to argorobots.com, which keeps the bank's tokens itself.</summary>
    [JsonPropertyName("connectionToken")]
    public string? ConnectionToken { get; set; }

    [JsonPropertyName("accounts")]
    public List<BankFeedAccount> Accounts { get; set; } = [];

    /// <summary>The first day of transactions to bring in.</summary>
    [JsonPropertyName("importFrom")]
    public DateTime? ImportFrom { get; set; }

    [JsonPropertyName("lastSyncTime")]
    public DateTime? LastSyncTime { get; set; }

    /// <summary>The expense category offered for the bank's own fees.</summary>
    [JsonPropertyName("feesCategoryId")]
    public string? FeesCategoryId { get; set; }

    /// <summary>Wise: a conversion's two lines are marked as a transfer between the business's own balances.</summary>
    [JsonPropertyName("conversionsAsTransfers")]
    public bool ConversionsAsTransfers { get; set; } = true;

    /// <summary>Qonto: receipts added in Qonto are attached to the expense their line matches.</summary>
    [JsonPropertyName("attachReceipts")]
    public bool AttachReceipts { get; set; } = true;

    /// <summary>Qonto: an expense recorded from a line takes the VAT amount and rate set on it in Qonto.</summary>
    [JsonPropertyName("useBankVat")]
    public bool UseBankVat { get; set; } = true;

    /// <summary>Card payments the bank has not settled yet are shown too, marked as pending.</summary>
    [JsonPropertyName("includePending")]
    public bool IncludePending { get; set; }

    /// <summary>Wise: the last day the business confirmed it is them, which Wise asks for every 90 days before statements can be read.</summary>
    [JsonPropertyName("approvedOn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? ApprovedOn { get; set; }

    [JsonPropertyName("syncHistory")]
    public List<FeedSyncRecord> SyncHistory { get; set; } = [];

    /// <summary>Why the connection ended (revoked, expired, disconnected), or null while it is live.</summary>
    [JsonPropertyName("endedReason")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EndedReason { get; set; }

    [JsonPropertyName("endedAt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? EndedAt { get; set; }
}

/// <summary>One account at a connected bank: a Wise currency balance or a Qonto business account.</summary>
public class BankFeedAccount
{
    /// <summary>The bank's own id for the account.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>The account's name at the bank, such as "Compte principal" or "EUR balance".</summary>
    [JsonPropertyName("bankName")]
    public string BankName { get; set; } = string.Empty;

    /// <summary>What Bank Matching calls the account, such as "Wise EUR".</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("currency")]
    public string Currency { get; set; } = string.Empty;

    /// <summary>The IBAN or account number with all but the last four characters hidden.</summary>
    [JsonPropertyName("maskedNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MaskedNumber { get; set; }

    /// <summary>The balance the bank reported at the last sync.</summary>
    [JsonPropertyName("balance")]
    public decimal Balance { get; set; }

    [JsonPropertyName("included")]
    public bool Included { get; set; } = true;

    [JsonPropertyName("lastSyncTime")]
    public DateTime? LastSyncTime { get; set; }

    /// <summary>Wise: the last day covered by the newest statement file imported for the balance.</summary>
    [JsonPropertyName("statementUpTo")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? StatementUpTo { get; set; }
}

/// <summary>One sync of a connected service, for the sync status list.</summary>
public class FeedSyncRecord
{
    [JsonPropertyName("at")]
    public DateTime At { get; set; }

    /// <summary>imported, nothing, cancelled, failed, approval (Wise wanted its 90-day approval) or ended (the provider stopped sharing).</summary>
    [JsonPropertyName("outcome")]
    public string Outcome { get; set; } = string.Empty;

    /// <summary>Square: the days of sales brought in.</summary>
    [JsonPropertyName("days")]
    public int Days { get; set; }

    /// <summary>Square: the payouts brought in.</summary>
    [JsonPropertyName("payouts")]
    public int Payouts { get; set; }

    /// <summary>A bank: the new lines brought into Bank Matching.</summary>
    [JsonPropertyName("lines")]
    public int Lines { get; set; }

    /// <summary>A bank: how many of the new lines matched a record in the books straight away.</summary>
    [JsonPropertyName("matched")]
    public int Matched { get; set; }

    /// <summary>Qonto: the receipts attached to expenses.</summary>
    [JsonPropertyName("receipts")]
    public int Receipts { get; set; }
}
