namespace ArgoBooks.Core.Models.Payroll.Ie.Rates;

/// <summary>An official page or document that figures in the edition were read from.</summary>
public sealed class IeSource
{
    /// <summary>The figures the source gives, such as "Standard rate band 46,500 (section 3)".</summary>
    [JsonPropertyName("covers")]
    public string Covers { get; set; } = string.Empty;

    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    /// <summary>The day the figures were checked against this source.</summary>
    [JsonPropertyName("checked")]
    public DateTime Checked { get; set; }
}
