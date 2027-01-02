using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models.SalesTax;

/// <summary>Whose tax a sale owes: the place the goods or services are supplied, and the codes for sales and purchases that cross the border.</summary>
public class PlaceOfSupplyRule
{
    public const string Customer = "customer";
    public const string Business = "business";

    /// <summary>One of customer or business.</summary>
    [JsonPropertyName("goods")]
    public string Goods { get; set; } = string.Empty;

    /// <summary>One of customer or business.</summary>
    [JsonPropertyName("services")]
    public string Services { get; set; } = string.Empty;

    [JsonPropertyName("exportCode")]
    public string ExportCode { get; set; } = string.Empty;

    [JsonPropertyName("businessServicesAbroadCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BusinessServicesAbroadCode { get; set; }

    /// <summary>The code for services to a business in a country outside the bloc this country belongs to; unset, those sales take businessServicesAbroadCode.</summary>
    [JsonPropertyName("businessServicesOutsideBlocCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BusinessServicesOutsideBlocCode { get; set; }

    /// <summary>The code for goods sold to a business with a tax number in another member of the bloc, such as a tax-free intra-EU supply; unset, those sales take exportCode.</summary>
    [JsonPropertyName("businessGoodsInBlocCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BusinessGoodsInBlocCode { get; set; }

    /// <summary>Groups of region names, every accepted spelling, that are each their own tax territory; regions in no group form the main territory, and goods between territories are exports.</summary>
    [JsonPropertyName("territories")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<List<string>>? Territories { get; set; }

    /// <summary>Places in other countries that this country's tax treats as its own, such as Liechtenstein for Switzerland.</summary>
    [JsonPropertyName("coveredAreas")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<CoveredArea>? CoveredAreas { get; set; }

    /// <summary>True when the territories other than the main one charge a tax of their own, such as the Canary Islands' IGIC, so the country's taxed codes never apply there.</summary>
    [JsonPropertyName("territoriesTaxedApart")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool TerritoriesTaxedApart { get; set; }

    [JsonPropertyName("importedServicesCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ImportedServicesCode { get; set; }

    [JsonPropertyName("exceptions")]
    public List<PlaceException> Exceptions { get; set; } = [];
}

/// <summary>A country, or the postal codes of part of one, that another country's tax covers, such as Büsingen am Hochrhein in Germany for Switzerland.</summary>
public class CoveredArea
{
    /// <summary>The ISO 3166 alpha-2 code.</summary>
    [JsonPropertyName("country")]
    public string Country { get; set; } = string.Empty;

    /// <summary>The postal codes the area is limited to, or null for the whole country.</summary>
    [JsonPropertyName("postalCodes")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? PostalCodes { get; set; }

    public bool Covers(string country, string? postalCode) =>
        string.Equals(Country, country, StringComparison.OrdinalIgnoreCase)
        && (PostalCodes == null || (postalCode != null && PostalCodes.Any(c => string.Equals(c.Trim(), postalCode.Trim(), StringComparison.OrdinalIgnoreCase))));
}

/// <summary>A product kind supplied somewhere other than the general rule says, such as land where it lies.</summary>
public class PlaceException
{
    [JsonPropertyName("productKind")]
    public string ProductKind { get; set; } = string.Empty;

    [JsonPropertyName("place")]
    public string Place { get; set; } = string.Empty;
}

/// <summary>Whether a seller based in another country owes this country's tax.</summary>
public class ForeignSellerRule
{
    public const string Owed = "owed";
    public const string NotOwed = "notOwed";
    public const string DigitalOnly = "digitalOnly";
    public const string ReverseCharge = "reverseCharge";

    /// <summary>One of owed or notOwed.</summary>
    [JsonPropertyName("goodsToConsumers")]
    public string GoodsToConsumers { get; set; } = string.Empty;

    /// <summary>One of owed, notOwed or digitalOnly.</summary>
    [JsonPropertyName("servicesToConsumers")]
    public string ServicesToConsumers { get; set; } = string.Empty;

    /// <summary>One of owed, notOwed or reverseCharge.</summary>
    [JsonPropertyName("servicesToBusinesses")]
    public string ServicesToBusinesses { get; set; } = string.Empty;
}
