using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models.SalesTax;

/// <summary>How a method works out the tax owed.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FilingMethodKind
{
    Regular,
    PercentOfSales,
    DeemedPurchaseShare
}

/// <summary>A way of working out a return, such as the regular method or a simplified scheme.</summary>
public class FilingMethodRule
{
    public const string TaxIncluded = "taxIncluded";
    public const string TaxExcluded = "taxExcluded";
    public const string Tax = "tax";
    public const string Turnover = "turnover";

    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("kind")]
    public FilingMethodKind Kind { get; set; }

    [JsonPropertyName("isDefault")]
    public bool IsDefault { get; set; }

    /// <summary>True when the business may count tax when it is paid rather than when it is invoiced.</summary>
    [JsonPropertyName("cashBasisAllowed")]
    public bool CashBasisAllowed { get; set; }

    /// <summary>True when the law counts the tax only when it is paid, as Mexico's IVA, so every registration on the method is on cash basis.</summary>
    [JsonPropertyName("cashBasisOnly")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CashBasisOnly { get; set; }

    /// <summary>Wording the law requires on the invoices of a registration on this method that counts tax when it is paid.</summary>
    [JsonPropertyName("cashBasisNote")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CashBasisNote { get; set; }

    /// <summary>What a scheme rate applies to: one of taxIncluded, taxExcluded or tax, or turnover for a levy on every home sale before tax whatever its code, such as Sri Lanka's SSCL.</summary>
    [JsonPropertyName("base")]
    public string Base { get; set; } = string.Empty;

    [JsonPropertyName("rates")]
    public List<SchemeRateRule> Rates { get; set; } = [];

    /// <summary>Percentage points taken off the scheme rate in the business's first year on it.</summary>
    [JsonPropertyName("firstYearReductionPoints")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? FirstYearReductionPoints { get; set; }

    /// <summary>A percentage of eligible sales credited against the scheme amount, up to the credit limit a tax year.</summary>
    [JsonPropertyName("creditPercent")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? CreditPercent { get; set; }

    [JsonPropertyName("creditLimit")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? CreditLimit { get; set; }

    /// <summary>True when tax paid on capital purchases is still claimed on top of the scheme.</summary>
    [JsonPropertyName("claimsCapitalPurchases")]
    public bool ClaimsCapitalPurchases { get; set; }

    /// <summary>The smallest total of one capital purchase, tax included and in the registration's currency, whose tax is claimed under <see cref="ClaimsCapitalPurchases"/>.</summary>
    [JsonPropertyName("capitalPurchaseMinimum")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? CapitalPurchaseMinimum { get; set; }

    /// <summary>True when the scheme still claims reverse-charge tax at its claimable share, as the regular method does.</summary>
    [JsonPropertyName("claimsReverseCharge")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ClaimsReverseCharge { get; set; }

    /// <summary>A percentage: when one tax rate's sales reach this share of an agency's sales in a period, every sale takes the row of that rate's largest part, as under CRA RC4058's 90% rule. Null gives each sale its own part's row.</summary>
    [JsonPropertyName("dominantShare")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? DominantShare { get; set; }

    /// <summary>The code every sale owed under this method starts with, in place of the region's default and product-kind codes, for businesses that may not charge the tax or charge one levy rate.</summary>
    [JsonPropertyName("defaultSalesCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DefaultSalesCode { get; set; }

    /// <summary>The most turnover in the previous year a business may have to use the method, the first entry matching its option and region; null when there is no limit.</summary>
    [JsonPropertyName("turnoverLimits")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<TurnoverLimitRule>? TurnoverLimits { get; set; }

    /// <summary>The turnover limit for a business with the scheme rate option and home region, or null when the method has none.</summary>
    public decimal? TurnoverLimitFor(string? option, string? region) =>
        TurnoverLimits?.FirstOrDefault(l =>
            (l.Options == null || (option != null && l.Options.Contains(option, StringComparer.OrdinalIgnoreCase)))
            && (l.Regions == null || (region != null && l.Regions.Contains(region, StringComparer.OrdinalIgnoreCase))))?.Amount;
}

/// <summary>A scheme's rate for one kind of business, from a start date.</summary>
public class SchemeRateRule
{
    [JsonPropertyName("option")]
    public string Option { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("region")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Region { get; set; }

    [JsonPropertyName("from")]
    public DateTime From { get; set; }

    /// <summary>A percentage: 16.5 means 16.5%.</summary>
    [JsonPropertyName("percent")]
    public decimal Percent { get; set; }

    /// <summary>The one part this rate is for, when a registration owes parts with their own scheme rates, such as GST and QST in Quebec.</summary>
    [JsonPropertyName("partId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PartId { get; set; }

    /// <summary>This part's own credit limit, used instead of the method's.</summary>
    [JsonPropertyName("creditLimit")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? CreditLimit { get; set; }

    /// <summary>A percentage of the base deducted with no limit on top of the method's credit, such as the 2.8% an Ontario goods business deducts on sales with GST only.</summary>
    [JsonPropertyName("uncappedCreditPercent")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? UncappedCreditPercent { get; set; }
}
