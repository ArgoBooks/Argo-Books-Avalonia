namespace ArgoBooks.Core.Models.Payroll.Sg.Rates;

/// <summary>The self-help group funds' tables and the wages below which none is taken.</summary>
public sealed class SgFundRates
{
    /// <summary>Total wages a month up to this pay no fund.</summary>
    [JsonPropertyName("minimumWages")]
    public decimal MinimumWages { get; set; }

    [JsonPropertyName("tables")]
    public List<SgFundTable> Tables { get; set; } = [];
}

/// <summary>One fund's amounts by total wages, and its payment code in the CPF submission.</summary>
public sealed class SgFundTable
{
    [JsonPropertyName("fund")]
    public SgFund Fund { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("paymentCode")]
    public string PaymentCode { get; set; } = string.Empty;

    /// <summary>Bands in rising order of wages, the last one open.</summary>
    [JsonPropertyName("bands")]
    public List<SgFundBand> Bands { get; set; } = [];
}

/// <summary>A fund's amount a month for total wages up to a limit.</summary>
public sealed class SgFundBand
{
    /// <summary>The highest total wages in the band; null for the last band.</summary>
    [JsonPropertyName("upTo")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? UpTo { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>MBMF's Mosque Building and Religious Education part; null for every other fund.</summary>
    [JsonPropertyName("mosqueAndEducation")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? MosqueAndEducation { get; set; }

    /// <summary>MBMF's Mendaki part; null for every other fund.</summary>
    [JsonPropertyName("mendaki")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Mendaki { get; set; }
}
