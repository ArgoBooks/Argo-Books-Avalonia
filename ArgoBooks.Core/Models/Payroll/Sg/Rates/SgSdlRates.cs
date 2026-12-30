namespace ArgoBooks.Core.Models.Payroll.Sg.Rates;

/// <summary>The Skills Development Levy the employer pays on each employee's wages.</summary>
public sealed class SgSdlRates
{
    [JsonPropertyName("ratePercent")]
    public decimal RatePercent { get; set; }

    /// <summary>The most wages a month the levy is worked out on.</summary>
    [JsonPropertyName("wageCap")]
    public decimal WageCap { get; set; }

    [JsonPropertyName("minimum")]
    public decimal Minimum { get; set; }

    [JsonPropertyName("maximum")]
    public decimal Maximum { get; set; }

    /// <summary>The UEN that SDL is paid to by PayNow in a month when nobody has CPF.</summary>
    [JsonPropertyName("payNowUen")]
    public string PayNowUen { get; set; } = string.Empty;
}
