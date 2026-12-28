namespace ArgoBooks.Core.Models.Payroll.India.Rates;

/// <summary>One state's Professional Tax and Labour Welfare Fund figures from a date.</summary>
public class IndiaStateRates
{
    /// <summary>The state's ISO code as the employee's work state holds it, such as MH.</summary>
    [JsonPropertyName("state")]
    public string State { get; set; } = string.Empty;

    /// <summary>The first pay date these figures apply to; null for the first version, which applies from the start of the edition.</summary>
    [JsonPropertyName("effectiveFrom")]
    public DateTime? EffectiveFrom { get; set; }
}
