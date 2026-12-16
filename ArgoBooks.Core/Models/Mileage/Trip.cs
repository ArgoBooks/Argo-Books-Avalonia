using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Common;

namespace ArgoBooks.Core.Models.Mileage;

/// <summary>One business trip, with the distance in the company's own unit.</summary>
public class Trip : IRecord
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("date")]
    public DateTime Date { get; set; }

    [JsonPropertyName("whereTo")]
    public string WhereTo { get; set; } = string.Empty;

    [JsonPropertyName("purpose")]
    public string Purpose { get; set; } = string.Empty;

    [JsonPropertyName("distance")]
    public decimal Distance { get; set; }

    /// <summary>The id the phone gave the trip, so a trip sent twice is only added once.</summary>
    [JsonPropertyName("phoneUid")]
    public string? PhoneUid { get; set; }

    [JsonPropertyName("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [JsonPropertyName("updatedAt")]
    public DateTime? UpdatedAt { get; set; }

    public Trip Clone() => (Trip)MemberwiseClone();

    /// <summary>Writes another copy's values over this one, except the id.</summary>
    public void CopyFrom(Trip other)
    {
        Date = other.Date;
        WhereTo = other.WhereTo;
        Purpose = other.Purpose;
        Distance = other.Distance;
        PhoneUid = other.PhoneUid;
        CreatedAt = other.CreatedAt;
        UpdatedAt = other.UpdatedAt;
    }
}
