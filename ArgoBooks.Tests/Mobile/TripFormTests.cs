using System.Globalization;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Shared.Mobile;
using Xunit;

namespace ArgoBooks.Tests.Mobile;

/// <summary>
/// The phone's Add trip form: the desktop turns away a trip missing any of its four fields, so each
/// one is asked for on the phone while it can still be fixed.
/// </summary>
public class TripFormTests
{
    private static readonly CultureInfo Culture = new("en-US");

    private static string? Validate(string date, string whereTo, string purpose, string distance, out CapturedTransaction? trip) =>
        TripForm.Validate(date, whereTo, purpose, distance, Culture, out trip);

    [Fact]
    public void TripForm_NeedsAllFourFields()
    {
        const string date = "Mar 4, 2026";
        var today = DateTime.Today.ToString(ReviewFieldParser.DateFormat, CultureInfo.InvariantCulture);

        Assert.Equal("Enter where you went.", Validate(date, " ", "Site visit", "12.4", out var trip));
        Assert.Null(trip);
        Assert.Equal("Enter what the trip was for.", Validate(date, "Client office", "", "12.4", out _));
        Assert.Equal("Enter a distance above zero.", Validate(date, "Client office", "Site visit", "0", out _));
        Assert.Equal("Enter a distance above zero.", Validate(date, "Client office", "Site visit", "abc", out _));
        Assert.Equal("Enter a distance above zero.", Validate(date, "Client office", "Site visit", "0.04", out _));
        Assert.Equal($"Enter the date like {today}.", Validate("someday", "Client office", "Site visit", "12.4", out _));
        Assert.Equal($"Enter the date like {today}.", Validate("", "Client office", "Site visit", "12.4", out _));

        Assert.Null(Validate(date, " Client office ", "Site visit", "12.35", out trip));
        Assert.Null(Validate(date, "Client office", "Site visit", "12.35", out var again));

        Assert.NotNull(trip);
        Assert.NotNull(trip.Trip);
        Assert.Equal(0m, trip.Total);
        Assert.False(string.IsNullOrWhiteSpace(trip.ScanUid));
        Assert.NotEqual(trip.ScanUid, again?.ScanUid);
        Assert.Equal(new DateTime(2026, 3, 4), trip.Trip.Date);
        Assert.Equal("Client office", trip.Trip.WhereTo);
        Assert.Equal("Site visit", trip.Trip.Purpose);
        Assert.Equal(12.4m, trip.Trip.Distance);
    }

    [Theory]
    [InlineData("miles", "1", "mile")]
    [InlineData("miles", "12", "miles")]
    [InlineData("km", "1", "km")]
    public void TripForm_ShowsTheUnitBesideTheDistance(string unit, string distance, string shown)
    {
        Assert.Equal(shown, TripForm.UnitText(unit, distance, Culture));
    }
}
