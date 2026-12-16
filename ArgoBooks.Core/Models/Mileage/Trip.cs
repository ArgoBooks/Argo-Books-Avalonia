using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Common;

namespace ArgoBooks.Core.Models.Mileage;

/// <summary>One trip in the mileage log, with the distance in the company's own unit.</summary>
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

    [JsonPropertyName("carId")]
    public string CarId { get; set; } = string.Empty;

    /// <summary>The employee who drove, or null when it was the user or someone typed in <see cref="DriverName"/>.</summary>
    [JsonPropertyName("driverEmployeeId")]
    public string? DriverEmployeeId { get; set; }

    [JsonPropertyName("driverName")]
    public string DriverName { get; set; } = string.Empty;

    [JsonPropertyName("paidByExpenseId")]
    public string? PaidByExpenseId { get; set; }

    [JsonPropertyName("paidByPayRunId")]
    public string? PaidByPayRunId { get; set; }

    /// <summary>What the trip was paid back at, kept so a later change to the rates never reprices it.</summary>
    [JsonPropertyName("paidAmount")]
    public decimal? PaidAmount { get; set; }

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
        CarId = other.CarId;
        DriverEmployeeId = other.DriverEmployeeId;
        DriverName = other.DriverName;
        PaidByExpenseId = other.PaidByExpenseId;
        PaidByPayRunId = other.PaidByPayRunId;
        PaidAmount = other.PaidAmount;
        PhoneUid = other.PhoneUid;
        CreatedAt = other.CreatedAt;
        UpdatedAt = other.UpdatedAt;
    }
}
