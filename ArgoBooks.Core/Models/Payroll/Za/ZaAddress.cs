namespace ArgoBooks.Core.Models.Payroll.Za;

/// <summary>A street address in the parts the IRP5 and the UIF declaration ask for.</summary>
public record ZaAddress
{
    [JsonPropertyName("unit")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Unit { get; set; }

    /// <summary>The name of the complex or building.</summary>
    [JsonPropertyName("complex")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Complex { get; set; }

    [JsonPropertyName("streetNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? StreetNumber { get; set; }

    /// <summary>The street or farm name.</summary>
    [JsonPropertyName("street")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Street { get; set; }

    [JsonPropertyName("suburb")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Suburb { get; set; }

    [JsonPropertyName("city")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? City { get; set; }

    /// <summary>Four digits for a South African address.</summary>
    [JsonPropertyName("postalCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PostalCode { get; set; }

    /// <summary>The two-letter country code from the e@syFile country list.</summary>
    [JsonPropertyName("country")]
    public string Country { get; set; } = "ZA";
}

/// <summary>A postal address that differs from the home address: a PO Box or Private Bag, or another street address in the inherited street parts.</summary>
public sealed record ZaPostalAddress : ZaAddress
{
    [JsonPropertyName("boxKind")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ZaBoxKind BoxKind { get; set; }

    [JsonPropertyName("boxNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BoxNumber { get; set; }

    [JsonPropertyName("postOffice")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PostOffice { get; set; }
}
