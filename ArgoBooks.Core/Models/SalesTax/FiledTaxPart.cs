namespace ArgoBooks.Core.Models.SalesTax;

/// <summary>One tax part's amounts as a return was filed with them.</summary>
public class FiledTaxPart
{
    [JsonPropertyName("agencyId")]
    public string AgencyId { get; set; } = string.Empty;

    [JsonPropertyName("partId")]
    public string PartId { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("collected")]
    public decimal Collected { get; set; }

    [JsonPropertyName("refunded")]
    public decimal Refunded { get; set; }

    [JsonPropertyName("claimedBack")]
    public decimal ClaimedBack { get; set; }

    [JsonPropertyName("reverseCharge")]
    public decimal ReverseCharge { get; set; }
}
