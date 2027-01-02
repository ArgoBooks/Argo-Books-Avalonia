using System.Text.Json.Serialization;
using ArgoBooks.Core.Enums;

namespace ArgoBooks.Core.Models.SalesTax;

/// <summary>One country's sales tax rules, or a bloc's such as the EU One Stop Shop, read from a sourced rules file.</summary>
public class SalesTaxRules
{
    /// <summary>The newest file layout this app reads; a downloaded or cached file with a higher number is refused.</summary>
    public const int CurrentFormatVersion = 3;

    [JsonPropertyName("formatVersion")]
    public int FormatVersion { get; set; }

    /// <summary>The ISO 3166 alpha-2 code, or the bloc's code such as EU.</summary>
    [JsonPropertyName("country")]
    public string Country { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>The bloc the country belongs to, such as EU.</summary>
    [JsonPropertyName("memberOf")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MemberOf { get; set; }

    /// <summary>Set only in a bloc's file.</summary>
    [JsonPropertyName("bloc")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BlocRules? Bloc { get; set; }

    [JsonPropertyName("revision")]
    public int Revision { get; set; }

    [JsonPropertyName("currency")]
    public string Currency { get; set; } = string.Empty;

    [JsonPropertyName("checkedOn")]
    public DateTime CheckedOn { get; set; }

    [JsonPropertyName("reviewBy")]
    public DateTime ReviewBy { get; set; }

    [JsonPropertyName("pricesIncludeTax")]
    public bool PricesIncludeTax { get; set; }

    /// <summary>Wording the law requires on every invoice a business in this country sends another business, registered or not, such as France's late-payment terms.</summary>
    [JsonPropertyName("businessInvoiceNote")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BusinessInvoiceNote { get; set; }

    [JsonPropertyName("agencies")]
    public List<TaxAgencyRule> Agencies { get; set; } = [];

    [JsonPropertyName("parts")]
    public List<TaxPartRule> Parts { get; set; } = [];

    [JsonPropertyName("codes")]
    public List<TaxCodeRule> Codes { get; set; } = [];

    [JsonPropertyName("placeOfSupply")]
    public PlaceOfSupplyRule PlaceOfSupply { get; set; } = new();

    [JsonPropertyName("foreignSellers")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ForeignSellerRule? ForeignSellers { get; set; }

    [JsonPropertyName("filingMethods")]
    public List<FilingMethodRule> FilingMethods { get; set; } = [];

    [JsonPropertyName("thresholds")]
    public List<ThresholdRule> Thresholds { get; set; } = [];

    /// <summary>When moving goods needs an e-way bill, or null in a country without them.</summary>
    [JsonPropertyName("ewayBill")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EwayBillRule? EwayBill { get; set; }

    [JsonPropertyName("sources")]
    public List<RulesSource> Sources { get; set; } = [];

    public TaxAgencyRule? Agency(string id) => Agencies.FirstOrDefault(a => a.Id == id);

    public TaxPartRule? Part(string id) => Parts.FirstOrDefault(p => p.Id == id);

    public TaxCodeRule? Code(string id) => Codes.FirstOrDefault(c => c.Id == id);
}

/// <summary>The bloc-wide rules for selling to consumers in other member countries.</summary>
public class BlocRules
{
    [JsonPropertyName("ossAgencyName")]
    public string OssAgencyName { get; set; } = string.Empty;

    [JsonPropertyName("ossFrequencies")]
    public List<SalesTaxFrequency> OssFrequencies { get; set; } = [];

    [JsonPropertyName("ossDue")]
    public List<DueRule> OssDue { get; set; } = [];

    /// <summary>Once sales to consumers in other member countries pass this amount in the current or the preceding calendar year, they owe each customer's country's tax.</summary>
    [JsonPropertyName("distanceSalesThreshold")]
    public decimal DistanceSalesThreshold { get; set; }

    [JsonPropertyName("thresholdCurrency")]
    public string ThresholdCurrency { get; set; } = string.Empty;

    /// <summary>Every member country's code, so a member without a rules file of its own is still known to be in the bloc.</summary>
    [JsonPropertyName("members")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Members { get; set; }
}

/// <summary>An official document a rules file's figures were taken from.</summary>
public record RulesSource(
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("edition")] string Edition,
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("file")] string File);
