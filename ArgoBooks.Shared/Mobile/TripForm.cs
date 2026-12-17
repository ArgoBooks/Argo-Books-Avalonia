using System.Globalization;
using ArgoBooks.Core.Services.Sync;

namespace ArgoBooks.Shared.Mobile;

/// <summary>Reads the phone's Add trip form, apart from its view model so it can be tested without a device.</summary>
public static class TripForm
{
    /// <summary>Returns what to fix, or null with <paramref name="trip"/> set to a new transaction carrying the trip.</summary>
    public static string? Validate(string? dateText, string? whereTo, string? purpose, string? distanceText, CultureInfo culture, out CapturedTransaction? trip)
    {
        trip = null;

        if (!ReviewFieldParser.TryParseDate(dateText, culture, out var date))
        {
            return $"Enter the date like {DateTime.Today.ToString(ReviewFieldParser.DateFormat, CultureInfo.InvariantCulture)}.";
        }

        if (string.IsNullOrWhiteSpace(whereTo))
        {
            return "Enter where you went.";
        }

        if (string.IsNullOrWhiteSpace(purpose))
        {
            return "Enter what the trip was for.";
        }

        if (!TryParseDistance(distanceText, culture, out var distance) || distance <= 0)
        {
            return "Enter a distance above zero.";
        }

        trip = new CapturedTransaction
        {
            Date = date.Date,
            ScanUid = Guid.NewGuid().ToString("N"),
            Trip = new CapturedTrip
            {
                Date = date.Date,
                WhereTo = whereTo.Trim(),
                Purpose = purpose.Trim(),
                Distance = distance,
            },
        };
        return null;
    }

    /// <summary>The unit beside the distance box: "mile" for exactly one, "miles" otherwise, or "km".</summary>
    public static string UnitText(string unit, string? distanceText, CultureInfo culture)
    {
        if (unit != MileageDto.Miles)
        {
            return MileageDto.Kilometres;
        }

        return TryParseDistance(distanceText, culture, out var distance) && distance == 1m ? "mile" : "miles";
    }

    // The desktop keeps one decimal place, so a distance is rounded here the same way and one that rounds to zero is caught while it can still be fixed.
    private static bool TryParseDistance(string? text, CultureInfo culture, out decimal distance)
    {
        var parsed = ReviewFieldParser.TryParseAmount(text, culture, out distance);
        distance = Math.Round(distance, 1, MidpointRounding.AwayFromZero);
        return parsed;
    }
}
