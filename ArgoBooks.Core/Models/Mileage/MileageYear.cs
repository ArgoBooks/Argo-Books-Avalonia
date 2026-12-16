using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models.Mileage;

/// <summary>The vehicle and odometer readings for one year of the mileage log.</summary>
public class MileageYear
{
    [JsonPropertyName("year")]
    public int Year { get; set; }

    [JsonPropertyName("vehicle")]
    public string Vehicle { get; set; } = string.Empty;

    [JsonPropertyName("odometerStart")]
    public decimal? OdometerStart { get; set; }

    [JsonPropertyName("odometerEnd")]
    public decimal? OdometerEnd { get; set; }

    public MileageYear Clone() => (MileageYear)MemberwiseClone();
}
