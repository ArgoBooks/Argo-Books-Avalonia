namespace ArgoBooks.Core.Models.Integrations;

/// <summary>A claim sent to the server whose answer was lost, with the key and ids to send it again exactly.</summary>
public class ShopifyPendingClaim
{
    [JsonPropertyName("key")]
    public string Key { get; set; } = string.Empty;

    [JsonPropertyName("orderIds")]
    public List<string> OrderIds { get; set; } = new();

    [JsonPropertyName("refundIds")]
    public List<string> RefundIds { get; set; } = new();

    [JsonPropertyName("payoutIds")]
    public List<string> PayoutIds { get; set; } = new();
}
