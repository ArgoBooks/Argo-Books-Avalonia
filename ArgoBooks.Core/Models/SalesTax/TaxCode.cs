namespace ArgoBooks.Core.Models.SalesTax;

/// <summary>A tax code the company made itself, such as a US combined rate or "Tax at 14%".</summary>
public class TaxCode
{
    /// <summary>The full code id, custom:{id}, as records store it.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("treatment")]
    public TaxTreatment Treatment { get; set; }

    /// <summary>The ISO 3166 alpha-2 code of the country the code is for.</summary>
    [JsonPropertyName("country")]
    public string Country { get; set; } = string.Empty;

    [JsonPropertyName("region")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Region { get; set; }

    /// <summary>True for the code the owner wants a new sale at the code's place to start with.</summary>
    [JsonPropertyName("isDefault")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsDefault { get; set; }

    [JsonPropertyName("parts")]
    public List<TaxCodePart> Parts { get; set; } = [];

    /// <summary>The e-invoice codes the owner picked once for this code, in a country with e-invoicing.</summary>
    [JsonPropertyName("eInvoice")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EInvoicing.Details.TaxCodeEInvoice? EInvoice { get; set; }
}

/// <summary>One tax in a custom code, owed to one agency at a fixed rate.</summary>
public class TaxCodePart
{
    /// <summary>Names the part on the records it was charged on; a new part takes <see cref="NewId"/>.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("agencyId")]
    public string AgencyId { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>A percentage: 5 means 5%.</summary>
    [JsonPropertyName("percent")]
    public decimal Percent { get; set; }

    /// <summary>The share of this tax paid on a purchase that the business can claim back, from 0 to 1.</summary>
    [JsonPropertyName("claimableShare")]
    public decimal ClaimableShare { get; set; } = 1;

    public static string NewId() => Guid.NewGuid().ToString("N");
}
