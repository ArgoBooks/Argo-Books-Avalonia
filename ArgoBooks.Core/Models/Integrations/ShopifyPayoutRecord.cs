namespace ArgoBooks.Core.Models.Integrations;

/// <summary>An imported Shopify payout, kept so a bank-statement import can ignore the matching deposit rather than count it twice.</summary>
public class ShopifyPayoutRecord
{
    /// <summary>The payout's Shopify gid, such as gid://shopify/ShopifyPaymentsPayout/7.</summary>
    [JsonPropertyName("payoutId")]
    public string PayoutId { get; set; } = string.Empty;

    /// <summary>In the smallest unit of <see cref="Currency"/>: cents for CAD, whole yen for JPY.</summary>
    [JsonPropertyName("amountCents")]
    public long AmountCents { get; set; }

    [JsonPropertyName("currency")]
    public string? Currency { get; set; }

    [JsonPropertyName("date")]
    public DateTime Date { get; set; }
}
