using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models.SalesTax;

/// <summary>The checked countries, written beside the rules files so the website page and the app list the same ones.</summary>
public class SalesTaxIndex
{
    [JsonPropertyName("generatedOn")]
    public DateTime GeneratedOn { get; set; }

    [JsonPropertyName("countries")]
    public List<SalesTaxIndexEntry> Countries { get; set; } = [];

    [JsonPropertyName("dropped")]
    public List<SalesTaxDropped> Dropped { get; set; } = [];
}

/// <summary>What one country's rules cover, in the words the website page shows.</summary>
public class SalesTaxIndexEntry
{
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("revision")]
    public int Revision { get; set; }

    [JsonPropertyName("checkedOn")]
    public DateTime CheckedOn { get; set; }

    [JsonPropertyName("reviewBy")]
    public DateTime ReviewBy { get; set; }

    /// <summary>Each part with its rate on the day the index was built, such as GST 5%.</summary>
    [JsonPropertyName("parts")]
    public List<string> Parts { get; set; } = [];

    /// <summary>The names of codes whose tax is only partly claimable on a purchase.</summary>
    [JsonPropertyName("partlyClaimable")]
    public List<string> PartlyClaimable { get; set; } = [];

    /// <summary>The simplified schemes, and Cash basis when a method allows it.</summary>
    [JsonPropertyName("schemes")]
    public List<string> Schemes { get; set; } = [];

    [JsonPropertyName("reverseCharge")]
    public bool ReverseCharge { get; set; }

    [JsonPropertyName("cashBasis")]
    public bool CashBasis { get; set; }

    [JsonPropertyName("pricesIncludeTax")]
    public bool PricesIncludeTax { get; set; }

    [JsonPropertyName("frequencies")]
    public List<string> Frequencies { get; set; } = [];

    /// <summary>True when the country's sellers can use a bloc's One Stop Shop.</summary>
    [JsonPropertyName("oss")]
    public bool Oss { get; set; }
}

/// <summary>A country that was checked once and has been taken off the list.</summary>
public record SalesTaxDropped(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("reason")] string Reason);
