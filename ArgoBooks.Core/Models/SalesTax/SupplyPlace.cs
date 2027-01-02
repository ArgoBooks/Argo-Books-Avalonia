namespace ArgoBooks.Core.Models.SalesTax;

/// <summary>Where a sale or purchase is taxed.</summary>
public class SupplyPlace
{
    /// <summary>The ISO 3166 alpha-2 code.</summary>
    [JsonPropertyName("country")]
    public string Country { get; set; } = string.Empty;

    [JsonPropertyName("region")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Region { get; set; }
}
