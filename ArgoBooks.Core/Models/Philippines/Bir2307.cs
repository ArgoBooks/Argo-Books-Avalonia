using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models.Philippines;

public sealed partial class CompanyPhilippines
{
    /// <summary>The BIR Form 2307 certificates customers sent for the tax they withheld from their payments.</summary>
    [JsonPropertyName("certificates2307")]
    public List<Bir2307> Certificates2307 { get; set; } = [];
}

/// <summary>The creditable tax a customer withholds from one invoice, fixed when the invoice was saved, in the invoice's currency.</summary>
public sealed record BirSaleWithholding
{
    [JsonPropertyName("atc")]
    public string Atc { get; init; } = string.Empty;

    /// <summary>The rate in percent, such as 2 for 2%.</summary>
    [JsonPropertyName("rate")]
    public decimal Rate { get; init; }

    /// <summary>The income payment the tax is worked out on: the amount before VAT.</summary>
    [JsonPropertyName("base")]
    public decimal Base { get; init; }

    [JsonPropertyName("tax")]
    public decimal Tax { get; init; }
}

public sealed partial class BirWithholdingCustomer
{
    /// <summary>The alphanumeric tax code the customer withholds under, such as WC160, as its BIR Form 2307 shows it.</summary>
    [JsonPropertyName("atc")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Atc { get; set; }
}

/// <summary>A BIR Form 2307 a customer sent: the quarter it covers, the income payments for each of its months and the tax withheld.</summary>
public sealed class Bir2307
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("customerId")]
    public string CustomerId { get; set; } = string.Empty;

    [JsonPropertyName("year")]
    public int Year { get; set; }

    /// <summary>The quarter, 1 to 4.</summary>
    [JsonPropertyName("quarter")]
    public int Quarter { get; set; }

    [JsonPropertyName("atc")]
    public string Atc { get; set; } = string.Empty;

    /// <summary>The income payments for the first, second and third month of the quarter.</summary>
    [JsonPropertyName("month1")]
    public decimal Month1 { get; set; }

    [JsonPropertyName("month2")]
    public decimal Month2 { get; set; }

    [JsonPropertyName("month3")]
    public decimal Month3 { get; set; }

    [JsonPropertyName("taxWithheld")]
    public decimal TaxWithheld { get; set; }

    [JsonIgnore]
    public decimal IncomePayments => Month1 + Month2 + Month3;
}
