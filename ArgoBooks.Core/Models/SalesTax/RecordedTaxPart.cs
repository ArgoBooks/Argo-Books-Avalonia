namespace ArgoBooks.Core.Models.SalesTax;

/// <summary>One tax part charged or paid on a record, with its amount fixed when the record was saved.</summary>
public class RecordedTaxPart
{
    [JsonPropertyName("agencyId")]
    public string AgencyId { get; set; } = string.Empty;

    [JsonPropertyName("partId")]
    public string PartId { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>A percentage: 5 means 5%.</summary>
    [JsonPropertyName("percent")]
    public decimal Percent { get; set; }

    /// <summary>The amount the part was charged on, before tax.</summary>
    [JsonPropertyName("taxable")]
    public decimal Taxable { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>The share of this part a purchase can claim back, from 0 to 1.</summary>
    [JsonPropertyName("claimableShare")]
    public decimal ClaimableShare { get; set; } = 1;

    /// <summary>True when the buyer owes the part itself, so it is not in the record's tax amount.</summary>
    [JsonPropertyName("reverseCharge")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ReverseCharge { get; set; }

    public RecordedTaxPart Clone() => (RecordedTaxPart)MemberwiseClone();
}
