using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models.Payroll.Us.Rates;

/// <summary>A local tax area such as a city or school district.</summary>
public class UsLocalAreaRates
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("state")]
    public string State { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("kind")]
    public string Kind { get; set; } = string.Empty;

    [JsonPropertyName("family")]
    public string Family { get; set; } = string.Empty;

    [JsonPropertyName("residentRate")]
    public decimal ResidentRate { get; set; }

    [JsonPropertyName("nonresidentRate")]
    public decimal NonresidentRate { get; set; }

    [JsonPropertyName("flatAmount")]
    public decimal? FlatAmount { get; set; }

    [JsonPropertyName("flatPer")]
    public string? FlatPer { get; set; }

    [JsonPropertyName("threshold")]
    public decimal? Threshold { get; set; }

    [JsonPropertyName("collectorId")]
    public string CollectorId { get; set; } = string.Empty;

    [JsonPropertyName("effectiveFrom")]
    public DateTime? EffectiveFrom { get; set; }

    [JsonPropertyName("retired")]
    public bool Retired { get; set; }

    [JsonPropertyName("replacedBy")]
    public string? ReplacedBy { get; set; }

    // Extra figures for the area's family of rules, read by that family's calculator.
    [JsonPropertyName("parameters")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public JsonElement Parameters { get; set; }

    /// <summary>How the rate reads on screen: a percent, or a dollar amount per period for flat taxes.</summary>
    [JsonIgnore]
    public string RateText
    {
        get
        {
            if (FlatAmount is { } flat)
            {
                return $"${flat.ToString("0.##", CultureInfo.InvariantCulture)} per {FlatPer}";
            }

            if (ResidentRate == 0 && NonresidentRate == 0 && Parameters.ValueKind == JsonValueKind.Object
                && Parameters.TryGetProperty("employerRate", out JsonElement employer))
            {
                return $"{Percent(employer.GetDecimal())} paid by the employer";
            }

            return ResidentRate == NonresidentRate
                ? Percent(ResidentRate)
                : $"{Percent(ResidentRate)} resident, {Percent(NonresidentRate)} non-resident";
        }
    }

    private static string Percent(decimal rate) =>
        (rate * 100).ToString("0.####", CultureInfo.InvariantCulture) + "%";
}

/// <summary>The body a local tax is paid to.</summary>
public class UsCollector
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("deposits")]
    public List<UsDepositOption> Deposits { get; set; } = [];
}
