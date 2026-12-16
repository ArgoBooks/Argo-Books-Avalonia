using System.Globalization;
using ArgoBooks.Core.Services.Mileage;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class MileageRatesTests
{
    [Theory]
    [InlineData("2024-12-31", "0.67")]
    [InlineData("2025-01-01", "0.70")]
    [InlineData("2026-06-30", "0.725")]
    [InlineData("2026-07-01", "0.76")]
    [InlineData("2023-12-31", null)]
    [InlineData("2027-01-01", null)]
    public void RateOn_FollowsTheDate(string date, string? rate)
    {
        var expected = rate == null ? (decimal?)null : decimal.Parse(rate, CultureInfo.InvariantCulture);

        Assert.Equal(expected, MileageRates.RateOn(DateTime.Parse(date, CultureInfo.InvariantCulture)));
    }
}
