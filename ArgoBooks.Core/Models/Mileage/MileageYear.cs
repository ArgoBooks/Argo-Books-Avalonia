using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models.Mileage;

/// <summary>One car's odometer readings for one year of the mileage log.</summary>
public class MileageYear
{
    [JsonPropertyName("year")]
    public int Year { get; set; }

    [JsonPropertyName("carId")]
    public string CarId { get; set; } = string.Empty;

    [JsonPropertyName("odometerStart")]
    public decimal? OdometerStart { get; set; }

    [JsonPropertyName("odometerEnd")]
    public decimal? OdometerEnd { get; set; }

    public MileageYear Clone() => (MileageYear)MemberwiseClone();
}
