using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models.Mileage;

/// <summary>A trip a pay run line pays back, with the amount it was priced at.</summary>
public class PaidTripAmount
{
    [JsonPropertyName("tripId")]
    public string TripId { get; set; } = string.Empty;

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }
}
