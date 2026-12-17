namespace ArgoBooks.Core.Models.Mileage;

/// <summary>
/// One car's trips and odometer readings for a year; <paramref name="TotalDistance"/> is null unless both readings are set and the end is above the start.
/// </summary>
public sealed record CarSummary(Car Car, int TripCount, decimal BusinessDistance, bool HasReadings, decimal? TotalDistance)
{
    /// <summary>Whether the trips add up to more than the readings allow.</summary>
    public bool TripsExceedReadings => HasReadings && BusinessDistance > (TotalDistance ?? 0);

    /// <summary>Whether both readings are set but the end is not above the start.</summary>
    public bool ReadingsBackwards => HasReadings && TotalDistance is null;

    /// <summary>The business share of the car's driving, which is only meaningful when the trips fit inside the readings.</summary>
    public decimal? BusinessPercent =>
        TotalDistance > 0 && BusinessDistance <= TotalDistance
            ? Math.Round(BusinessDistance / TotalDistance.Value * 100m, 1, MidpointRounding.AwayFromZero)
            : null;
}
