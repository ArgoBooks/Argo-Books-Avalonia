using ArgoBooks.Core.Enums;

namespace ArgoBooks.Core.Models.SalesTax;

/// <summary>An agency the business is registered with, and how it files there.</summary>
public class TaxRegistration
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>The ISO 3166 alpha-2 code of the country whose rules the registration follows.</summary>
    [JsonPropertyName("country")]
    public string Country { get; set; } = string.Empty;

    /// <summary>A rules file's agency id such as ca-cra, or custom:{CC} for a country Argo Books hasn't checked.</summary>
    [JsonPropertyName("agencyId")]
    public string AgencyId { get; set; } = string.Empty;

    [JsonPropertyName("frequency")]
    public SalesTaxFrequency Frequency { get; set; }

    /// <summary>The month (1 to 12) the registration's tax year starts in.</summary>
    [JsonPropertyName("yearStartMonth")]
    public int YearStartMonth { get; set; } = 1;

    /// <summary>A filing method id from the rules file, such as regular or quick.</summary>
    [JsonPropertyName("filingMethodId")]
    public string FilingMethodId { get; set; } = "regular";

    /// <summary>True when tax counts when it is paid rather than when it is invoiced.</summary>
    [JsonPropertyName("cashBasis")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CashBasis { get; set; }

    /// <summary>The scheme rate option chosen, such as services for the Quick Method.</summary>
    [JsonPropertyName("schemeOption")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SchemeOption { get; set; }

    /// <summary>The surcharge rate option chosen, such as where in China the business is located; null takes each surcharge's first option.</summary>
    [JsonPropertyName("surchargeOption")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SurchargeOption { get; set; }

    /// <summary>The day the business registered for VAT, which a scheme's first-year reduction counts from (HMRC VAT Notice 733 §4.7).</summary>
    [JsonPropertyName("schemeStart")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? SchemeStart { get; set; }

    /// <summary>The registration number the agency gave, such as a GST/HST or VAT number.</summary>
    [JsonPropertyName("number")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Number { get; set; }

    /// <summary>True for a registration in the business's own country.</summary>
    [JsonPropertyName("isHome")]
    public bool IsHome { get; set; }

    /// <summary>True for a One Stop Shop registration covering sales to consumers in other member countries.</summary>
    [JsonPropertyName("isOss")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsOss { get; set; }

    /// <summary>True when an Australian business reports GST to the ATO by full reporting, with G2, G3, G10 and G11, rather than Simpler BAS.</summary>
    [JsonPropertyName("fullReporting")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool FullReporting { get; set; }

    /// <summary>True when the agency granted its longer time to file, such as Germany's Dauerfristverlängerung.</summary>
    [JsonPropertyName("dueExtended")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DueExtended { get; set; }

    /// <summary>The ids of the agency's registration options the business ticked, such as a small low-profit enterprise in China.</summary>
    [JsonPropertyName("options")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Options { get; set; }

    /// <summary>A GST registration's legal and trade names, start date, monthly payment choice and export LUTs.</summary>
    [JsonPropertyName("india")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public India.GstRegistrationDetails? India { get; set; }

    /// <summary>The payments on account made for each tax year, in the registration's currency.</summary>
    [JsonPropertyName("advances")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<SalesTaxAdvance>? Advances { get; set; }

    /// <summary>A copy that shares its lists and details, for working a return out under other settings without changing the registration.</summary>
    public TaxRegistration ShallowCopy() => (TaxRegistration)MemberwiseClone();
}

/// <summary>A payment on account for the tax year starting in <see cref="Year"/>.</summary>
public class SalesTaxAdvance
{
    [JsonPropertyName("year")]
    public int Year { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }
}
