namespace ArgoBooks.Core.Models.Payroll.Ie.Rates;

/// <summary>A public holiday on the day it falls in the year.</summary>
public sealed class IePublicHoliday
{
    [JsonPropertyName("date")]
    public DateTime Date { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;
}
