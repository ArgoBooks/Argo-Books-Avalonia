using ArgoBooks.Core.Enums;

namespace ArgoBooks.Core.Models.Mileage;

/// <summary>
/// The trips and odometer readings of one year, and the share of the driving that was for business.
/// <paramref name="TotalDistance"/> is null unless both readings are set and the end is above the start.
/// </summary>
public sealed record MileageSummary(
    int Year,
    DistanceUnit Unit,
    int TripCount,
    decimal BusinessDistance,
    bool HasReadings,
    decimal? TotalDistance)
{
    /// <summary>The business share of all driving, which is only meaningful when the trips fit inside the readings.</summary>
    public decimal? BusinessPercent =>
        TotalDistance > 0 && BusinessDistance <= TotalDistance
            ? Math.Round(BusinessDistance / TotalDistance.Value * 100m, 1, MidpointRounding.AwayFromZero)
            : null;

    /// <summary>Whether the trips add up to more than the readings allow.</summary>
    public bool TripsExceedReadings => HasReadings && BusinessDistance > (TotalDistance ?? 0);

    /// <summary>The percent to show from the log, which is nothing for a year with no trips.</summary>
    public decimal? LogPercent => TripCount > 0 ? BusinessPercent : null;

    /// <summary>Whether there are trips but no usable pair of readings.</summary>
    public bool MissingReadings => TripCount > 0 && !HasReadings;
}
