namespace ArgoBooks.Core.Models.Integrations;

/// <summary>
/// Container for third-party data integrations (import a user's own provider
/// activity into their books). Stripe is the first; others slot in beside it.
/// </summary>
public class IntegrationsSettings
{
    [JsonPropertyName("stripe")]
    public StripeIntegrationSettings Stripe { get; set; } = new();

    /// <summary>
    /// The Argo Books public API: data pushed in by developers the merchant has
    /// issued a key to. Inbound rather than fetched, but it imports through the
    /// same preview-then-single-undo flow as Stripe.
    /// </summary>
    [JsonPropertyName("argoApi")]
    public ArgoApiIntegrationSettings ArgoApi { get; set; } = new();

    /// <summary>The merchant's Shopify store, paired through the Argo Books app in Shopify.</summary>
    [JsonPropertyName("shopify")]
    public ShopifyIntegrationSettings Shopify { get; set; } = new();

    /// <summary>The merchant's Salla store as the file has it, left out of the file until Salla is first used.</summary>
    [JsonPropertyName("salla")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SallaIntegrationSettings? SallaIfUsed { get; set; }

    /// <summary>The merchant's Salla store, paired through the Argo Books app in Salla.</summary>
    [JsonIgnore]
    public SallaIntegrationSettings Salla { get => SallaIfUsed ??= new(); set => SallaIfUsed = value; }

    /// <summary>The user's Steamworks partner account, read with a Financial API group key.</summary>
    [JsonPropertyName("steam")]
    public SteamIntegrationSettings Steam { get; set; } = new();

    /// <summary>The seller's Square account as the file has it, left out of the file until Square is first used.</summary>
    [JsonPropertyName("square")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SquareIntegrationSettings? SquareIfUsed { get; set; }

    /// <summary>The seller's Square account: daily sales, tips, refunds, card fees and payouts.</summary>
    [JsonIgnore]
    public SquareIntegrationSettings Square { get => SquareIfUsed ??= new(); set => SquareIfUsed = value; }

    /// <summary>The business's Wise account as the file has it, left out of the file until Wise is first used.</summary>
    [JsonPropertyName("wise")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BankFeedSettings? WiseIfUsed { get; set; }

    /// <summary>The business's Wise account: each currency balance comes into Bank Matching.</summary>
    [JsonIgnore]
    public BankFeedSettings Wise { get => WiseIfUsed ??= new(); set => WiseIfUsed = value; }

    /// <summary>The business's Qonto accounts as the file has them, left out of the file until Qonto is first used.</summary>
    [JsonPropertyName("qonto")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BankFeedSettings? QontoIfUsed { get; set; }

    /// <summary>The business's Qonto accounts, with the receipts added in Qonto.</summary>
    [JsonIgnore]
    public BankFeedSettings Qonto { get => QontoIfUsed ??= new() { ConversionsAsTransfers = false }; set => QontoIfUsed = value; }
}
