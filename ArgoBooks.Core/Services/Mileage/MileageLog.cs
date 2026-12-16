using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Services.Payroll;

namespace ArgoBooks.Core.Services.Mileage;

/// <summary>Reads the trips and odometer readings of a company and works out how much of the driving was for business.</summary>
public static class MileageLog
{
    /// <summary>Miles in the United States and kilometres everywhere else.</summary>
    public static DistanceUnit UnitFor(CompanyData data) =>
        CraFormat.IsUnitedStates(data.Settings.Company.Country) ? DistanceUnit.Miles : DistanceUnit.Kilometres;

    public static string UnitText(DistanceUnit unit, decimal distance) =>
        unit == DistanceUnit.Kilometres ? "km" : distance == 1m ? "mile" : "miles";

    /// <summary>The number with thousands separators and at most one decimal place.</summary>
    public static string FormatNumber(decimal value) =>
        value.ToString("#,##0.#", CultureInfo.InvariantCulture);

    public static string FormatDistance(decimal distance, DistanceUnit unit) =>
        $"{FormatNumber(distance)} {UnitText(unit, distance)}";

    public static decimal RoundDistance(decimal value) =>
        Math.Round(value, 1, MidpointRounding.AwayFromZero);

    /// <summary>The trips made in a year, newest first.</summary>
    public static IReadOnlyList<Trip> TripsIn(CompanyData data, int year) =>
        data.Trips
            .Where(t => t.Date.Year == year)
            .OrderByDescending(t => t.Date)
            .ThenByDescending(t => t.CreatedAt)
            .ToList();

    public static MileageYear? YearOf(CompanyData data, int year) =>
        data.MileageYears.FirstOrDefault(y => y.Year == year);

    public static MileageSummary For(CompanyData data, int year)
    {
        var trips = TripsIn(data, year);
        var readings = YearOf(data, year);
        var hasReadings = readings is { OdometerStart: not null, OdometerEnd: not null };
        decimal? total = hasReadings && readings!.OdometerEnd > readings.OdometerStart
            ? readings.OdometerEnd - readings.OdometerStart
            : null;

        return new MileageSummary(year, UnitFor(data), trips.Count, trips.Sum(t => t.Distance), hasReadings, total);
    }

    /// <summary>The years with trips or readings, and the current year, newest first.</summary>
    public static IReadOnlyList<int> Years(CompanyData data) =>
        data.Trips.Select(t => t.Date.Year)
            .Concat(data.MileageYears.Select(y => y.Year))
            .Append(DateTime.Today.Year)
            .Distinct()
            .OrderDescending()
            .ToList();
}
