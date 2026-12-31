using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models.SalesTax;

/// <summary>One tax a code can be made of, such as GST or a province's sales tax, with its rates by start date.</summary>
public class TaxPartRule
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>The agency the part is owed to.</summary>
    [JsonPropertyName("agencyId")]
    public string AgencyId { get; set; } = string.Empty;

    /// <summary>The agency the part is owed to instead when the business is based in one of these regions.</summary>
    [JsonPropertyName("agencyForHomeRegion")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? AgencyForHomeRegion { get; set; }

    [JsonPropertyName("rates")]
    public List<DatedRate> Rates { get; set; } = [];

    /// <summary>The share of this tax paid on a purchase that the business can claim back, from 0 to 1.</summary>
    [JsonPropertyName("claimableShare")]
    public decimal ClaimableShare { get; set; } = 1;

    /// <summary>Other names receipts print for this tax, used to match scanned amounts.</summary>
    [JsonPropertyName("aliases")]
    public List<string> Aliases { get; set; } = [];

    /// <summary>The rate in force on the date, or null before the first rate starts.</summary>
    public decimal? PercentOn(DateTime date) =>
        Rates.Where(r => r.From.Date <= date.Date).OrderBy(r => r.From).LastOrDefault()?.Percent;
}

/// <summary>A part's rate from a start date until the next one starts.</summary>
public class DatedRate
{
    [JsonPropertyName("from")]
    public DateTime From { get; set; }

    /// <summary>A percentage: 5 means 5%.</summary>
    [JsonPropertyName("percent")]
    public decimal Percent { get; set; }
}

/// <summary>How a code treats a sale or purchase.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TaxTreatment
{
    Standard,
    Reduced,
    ZeroRated,
    Exempt,
    OutOfScope,
    ReverseCharge,
    PartlyClaimable
}

/// <summary>A tax code a country's rules offer, made of parts.</summary>
public class TaxCodeRule
{
    public const string HomeRegion = "homeRegion";
    public const string OtherRegion = "otherRegion";
    public const string Goods = "goods";
    public const string Services = "services";

    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>The name shown, which may hold {rate} or {rate:partId} so a rate change needs no new name.</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("treatment")]
    public TaxTreatment Treatment { get; set; }

    /// <summary>The province or state the code is for, or null for the whole country.</summary>
    [JsonPropertyName("region")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Region { get; set; }

    /// <summary>One of homeRegion (the place is in the business's own region) or otherRegion (another region of the country), or null for anywhere, as India's CGST + SGST and IGST.</summary>
    [JsonPropertyName("within")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Within { get; set; }

    [JsonPropertyName("parts")]
    public List<CodePartRule> Parts { get; set; } = [];

    /// <summary>The product kind from SalesTaxKinds this code is the default for.</summary>
    [JsonPropertyName("productKind")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ProductKind { get; set; }

    /// <summary>The purchase kind from SalesTaxKinds this code is the default for.</summary>
    [JsonPropertyName("purchaseKind")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PurchaseKind { get; set; }

    [JsonPropertyName("forSales")]
    public bool ForSales { get; set; } = true;

    [JsonPropertyName("forPurchases")]
    public bool ForPurchases { get; set; } = true;

    /// <summary>True for the sales code a new sale in the code's region starts with.</summary>
    [JsonPropertyName("isDefault")]
    public bool IsDefault { get; set; }

    /// <summary>One of goods or services when the code is the default only for that supply, such as GST alone on BC services; null for both.</summary>
    [JsonPropertyName("supply")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Supply { get; set; }

    /// <summary>Wording the law requires on an invoice that uses this code.</summary>
    [JsonPropertyName("invoiceNote")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InvoiceNote { get; set; }

    /// <summary>True when the owner's local rate at the place still applies on top of this code's state parts, as Tennessee's local tax does on food.</summary>
    [JsonPropertyName("keepsLocalTax")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool KeepsLocalTax { get; set; }

    /// <summary>The registration option a business ticks when its locality charges no local tax on this kind either, so the code is used without the owner's local rate, as in New York City for clothing under $110.</summary>
    [JsonPropertyName("localExemptOption")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LocalExemptOption { get; set; }

    /// <summary>The code applies only to a product whose own price is under this amount, as New York's clothing under $110; null for any price.</summary>
    [JsonPropertyName("priceUnder")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? PriceUnder { get; set; }

    /// <summary>The first this much of each item's price is not taxed and the parts apply to the rest, as Massachusetts clothing over $175; null when the whole price is taxed.</summary>
    [JsonPropertyName("exemptPerItem")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? ExemptPerItem { get; set; }

    /// <summary>True when the law forbids an invoice with this code to mention the tax at all, such as the Dutch small business scheme, so no rate is printed.</summary>
    [JsonPropertyName("noTaxMention")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool NoTaxMention { get; set; }

    /// <summary>The kind of document a sale with only this code is issued on, such as billOfSupply, from the agency's documentTitles; null for the agency's invoice title.</summary>
    [JsonPropertyName("documentKind")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DocumentKind { get; set; }

    /// <summary>The code's e-invoice category and each country's own codes for it, for the countries with e-invoicing.</summary>
    [JsonPropertyName("eInvoice")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EInvoicing.Details.TaxCodeEInvoice? EInvoice { get; set; }
}

/// <summary>A part in a code, with the code's own claimable share when it differs from the part's.</summary>
public class CodePartRule
{
    [JsonPropertyName("partId")]
    public string PartId { get; set; } = string.Empty;

    [JsonPropertyName("claimableShare")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? ClaimableShare { get; set; }
}
