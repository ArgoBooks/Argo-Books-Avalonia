using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models.Entities;

/// <summary>A contractor's slip amount for one tax year, in the slip's currency (CAD in Canada, USD in the US).</summary>
public class ContractorSlipAmount
{
    [JsonPropertyName("supplierId")]
    public string SupplierId { get; set; } = string.Empty;

    [JsonPropertyName("taxYear")]
    public int TaxYear { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }
}
