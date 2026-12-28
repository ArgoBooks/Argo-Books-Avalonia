using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Common;

namespace ArgoBooks.Core.Models.Mileage;

/// <summary>A car in the mileage log: the business's own, or someone's own car whose trips are paid back to them.</summary>
public class Car : IRecord
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("kind")]
    public CarKind Kind { get; set; }

    /// <summary>The employee a Personal car belongs to, or null when it belongs to someone not on payroll.</summary>
    [JsonPropertyName("ownerEmployeeId")]
    public string? OwnerEmployeeId { get; set; }

    /// <summary>Always a copy of the owner's name, kept for display if the employee goes.</summary>
    [JsonPropertyName("ownerName")]
    public string OwnerName { get; set; } = string.Empty;

    /// <summary>What the car runs on, which New Zealand's, Ireland's, France's and Poland's rates depend on. Null reads as petrol.</summary>
    [JsonPropertyName("fuel")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CarFuel? Fuel { get; set; }

    /// <summary>The engine size or fiscal horsepower that Ireland's, Poland's and France's rates depend on. Null reads as the country's usual size.</summary>
    [JsonPropertyName("size")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CarSize? Size { get; set; }

    [JsonPropertyName("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [JsonPropertyName("updatedAt")]
    public DateTime? UpdatedAt { get; set; }

    public Car Clone() => (Car)MemberwiseClone();
}

/// <summary>Whose car it is, which decides whether its trips count as business use or are paid back.</summary>
public enum CarKind
{
    Business,
    Personal
}

/// <summary>What a car runs on, for the countries whose mileage rate depends on it.</summary>
public enum CarFuel
{
    Petrol,
    Diesel,
    Hybrid,
    Electric
}

/// <summary>How big a car is, for the countries whose mileage rate depends on it: engine size in Ireland and Poland, fiscal horsepower (CV) in France.</summary>
public enum CarSize
{
    EngineUpTo1200,
    Engine1201To1500,
    Engine1501AndOver,
    Cv3OrLess,
    Cv4,
    Cv5,
    Cv6,
    Cv7OrMore,
    EngineUpTo900,
    EngineOver900
}
