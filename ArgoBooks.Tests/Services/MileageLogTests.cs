using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Services.Mileage;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class MileageLogTests
{
    private static CompanyData Company(string? country = "Canada") =>
        new() { Settings = { Company = { Country = country } } };

    private static Trip TripOn(DateTime date, decimal distance) =>
        new() { Id = $"TRIP-{Guid.NewGuid():N}", Date = date, Distance = distance };

    private static void Readings(CompanyData data, int year, decimal? start, decimal? end) =>
        data.MileageYears.Add(new MileageYear { Year = year, OdometerStart = start, OdometerEnd = end });

    [Fact]
    public void BusinessUse_IsTripsOverTheReadings()
    {
        var data = Company();
        data.Trips.Add(TripOn(new DateTime(2025, 3, 1), 4000m));
        data.Trips.Add(TripOn(new DateTime(2025, 6, 1), 4420m));
        Readings(data, 2025, 41800m, 53000m);

        var summary = MileageLog.For(data, 2025);

        Assert.Equal(8420m, summary.BusinessDistance);
        Assert.Equal(11200m, summary.TotalDistance);
        Assert.Equal(75.2m, summary.BusinessPercent);
        Assert.Equal(75.2m, summary.LogPercent);
    }

    [Fact]
    public void BusinessUse_NeedsBothReadings()
    {
        var data = Company();
        data.Trips.Add(TripOn(new DateTime(2025, 3, 1), 100m));
        Readings(data, 2025, 41800m, null);

        var summary = MileageLog.For(data, 2025);

        Assert.False(summary.HasReadings);
        Assert.Null(summary.TotalDistance);
        Assert.Null(summary.BusinessPercent);
        Assert.True(summary.MissingReadings);
    }

    [Fact]
    public void TripsAboveTheReadings_HaveNoPercent()
    {
        var data = Company();
        data.Trips.Add(TripOn(new DateTime(2025, 3, 1), 500m));
        Readings(data, 2025, 1000m, 1300m);

        var summary = MileageLog.For(data, 2025);

        Assert.True(summary.TripsExceedReadings);
        Assert.Null(summary.BusinessPercent);
    }

    [Fact]
    public void EndNotAboveStart_WithTrips_IsTripsAboveTheReadings()
    {
        var data = Company();
        data.Trips.Add(TripOn(new DateTime(2025, 3, 1), 50m));
        Readings(data, 2025, 1000m, 900m);

        var summary = MileageLog.For(data, 2025);

        Assert.Null(summary.TotalDistance);
        Assert.True(summary.TripsExceedReadings);
    }

    [Fact]
    public void TripsInOtherYears_AreNotCounted()
    {
        var data = Company();
        data.Trips.Add(TripOn(new DateTime(2024, 12, 31), 10m));
        data.Trips.Add(TripOn(new DateTime(2025, 1, 1), 20m));

        Assert.Equal(1, MileageLog.For(data, 2024).TripCount);
        Assert.Equal(10m, MileageLog.For(data, 2024).BusinessDistance);
        Assert.Equal(1, MileageLog.For(data, 2025).TripCount);
        Assert.Equal(20m, MileageLog.For(data, 2025).BusinessDistance);
    }

    [Fact]
    public void Years_IncludeTheCurrentYear()
    {
        var data = Company();
        data.Trips.Add(TripOn(new DateTime(2023, 5, 1), 10m));
        data.Trips.Add(TripOn(new DateTime(DateTime.Today.Year, 1, 1), 10m));
        Readings(data, 2023, null, null);

        var years = MileageLog.Years(data);

        Assert.Equal([DateTime.Today.Year, 2023], years);
    }

    [Theory]
    [InlineData("United States", DistanceUnit.Miles)]
    [InlineData("Canada", DistanceUnit.Kilometres)]
    [InlineData("France", DistanceUnit.Kilometres)]
    public void Unit_FollowsTheCountry(string country, DistanceUnit expected) =>
        Assert.Equal(expected, MileageLog.UnitFor(Company(country)));

    [Fact]
    public void FormatDistance_BranchesOnOne()
    {
        Assert.Equal("8,420 km", MileageLog.FormatDistance(8420m, DistanceUnit.Kilometres));
        Assert.Equal("1 mile", MileageLog.FormatDistance(1m, DistanceUnit.Miles));
        Assert.Equal("12.5 miles", MileageLog.FormatDistance(12.5m, DistanceUnit.Miles));
        Assert.Equal("2 miles", MileageLog.FormatDistance(2m, DistanceUnit.Miles));
    }
}
