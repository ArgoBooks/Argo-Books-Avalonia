using ArgoBooks.Core.Enums;

namespace ArgoBooks.Core.Models.Mileage;

/// <summary>
/// One year's trips and odometer readings across the business cars with trips or both readings that year; <paramref name="TotalDistance"/> is null unless every one of them has both readings with the end above the start.
/// </summary>
public sealed record MileageSummary(
    int Year,
    DistanceUnit Unit,
    int TripCount,
    decimal BusinessDistance,
    bool HasReadings,
    decimal? TotalDistance,
    bool AnyCarExceeds = false,
    int BusinessCarCount = 0)
{
    /// <summary>The business share of all driving, which is only meaningful when every car's trips fit inside its readings.</summary>
    public decimal? BusinessPercent =>
        !TripsExceedReadings && TotalDistance > 0 && BusinessDistance <= TotalDistance
            ? Math.Round(BusinessDistance / TotalDistance.Value * 100m, 1, MidpointRounding.AwayFromZero)
            : null;

    /// <summary>Whether the trips add up to more than the readings allow, for the cars together or for any one of them.</summary>
    public bool TripsExceedReadings => AnyCarExceeds || (HasReadings && BusinessDistance > (TotalDistance ?? 0));

    /// <summary>The percent to show from the log, which is nothing for a year with no trips.</summary>
    public decimal? LogPercent => TripCount > 0 ? BusinessPercent : null;

    /// <summary>Whether there are trips but no usable pair of readings.</summary>
    public bool MissingReadings => TripCount > 0 && !HasReadings;
}
