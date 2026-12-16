using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models.Entities;

/// <summary>The business-use shares the user entered for one tax year.</summary>
public class TaxSummaryYear
{
    [JsonPropertyName("year")]
    public int Year { get; set; }

    [JsonPropertyName("vehiclePercent")]
    public decimal VehiclePercent { get; set; }

    [JsonPropertyName("homePercent")]
    public decimal HomePercent { get; set; }

    [JsonPropertyName("homeSquareFeet")]
    public decimal HomeSquareFeet { get; set; }

    [JsonPropertyName("businessSquareFeet")]
    public decimal BusinessSquareFeet { get; set; }
}
