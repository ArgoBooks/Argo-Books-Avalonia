using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models.Pakistan;

/// <summary>How FBR counts a buyer for sales tax, sent with each invoice as buyerRegistrationType.</summary>
public enum FbrBuyerType
{
    Registered,
    /// <summary>Not registered for sales tax, or registered but not on the Active Taxpayers List, so the sale carries further tax.</summary>
    Unregistered
}

/// <summary>A Pakistani company's customer as FBR sees them. Their NTN, or CNIC for a person, is <see cref="Entities.Customer.TaxNumber"/>.</summary>
public sealed record CustomerPakistan
{
    [JsonPropertyName("buyerType")]
    public FbrBuyerType BuyerType { get; set; } = FbrBuyerType.Registered;

    /// <summary>The province the goods go to, as FBR's province list names it, such as PUNJAB or SINDH.</summary>
    [JsonPropertyName("province")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Province { get; set; }

    /// <summary>What FBR said the last time the number was checked: Registered or unregistered, and Active or In-Active.</summary>
    [JsonPropertyName("fbrRegistration")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FbrRegistration { get; set; }

    [JsonPropertyName("fbrActive")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? FbrActive { get; set; }

    [JsonPropertyName("checkedOn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? CheckedOn { get; set; }
}

/// <summary>A Pakistani company's invoice facts that FBR Digital Invoicing needs beyond the lines.</summary>
public sealed record InvoicePakistan
{
    /// <summary>FBR's sale type for every line, such as "Goods at standard rate (default)".</summary>
    [JsonPropertyName("saleType")]
    public string SaleType { get; set; } = Services.Pakistan.FbrDigitalInvoicing.StandardSaleType;

    [JsonPropertyName("buyerType")]
    public FbrBuyerType BuyerType { get; set; } = FbrBuyerType.Registered;

    [JsonPropertyName("sellerProvince")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SellerProvince { get; set; }

    [JsonPropertyName("buyerProvince")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BuyerProvince { get; set; }

    /// <summary>Sales tax the buyer withholds as a withholding agent, sent as salesTaxWithheldAtSource; FBR takes only nil or the whole tax.</summary>
    [JsonPropertyName("withheld")]
    public decimal Withheld { get; set; }
}
