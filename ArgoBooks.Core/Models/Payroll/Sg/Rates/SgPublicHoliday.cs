namespace ArgoBooks.Core.Models.Payroll.Sg.Rates;

/// <summary>A public holiday on the day MOM gives it, before any move off a rest day.</summary>
public sealed class SgPublicHoliday
{
    [JsonPropertyName("date")]
    public DateTime Date { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;
}
