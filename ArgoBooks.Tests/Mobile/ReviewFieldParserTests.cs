using System.Globalization;
using ArgoBooks.Shared.Mobile;
using Xunit;

namespace ArgoBooks.Tests.Mobile;

/// <summary>
/// The phone's Review screen takes the total, tax and date as typed text, so it has to read them the
/// way the phone's owner writes them, and say so when it can't rather than book a different figure.
/// </summary>
public class ReviewFieldParserTests
{
    [Theory]
    [InlineData("12,50", "de-DE", "12.50")]
    [InlineData("12,50", "en-US", "12.50")]
    [InlineData("12.50", "de-DE", "12.50")]
    [InlineData("1,250", "en-US", "1250")]
    [InlineData("1.250", "de-DE", "1250")]
    [InlineData("1,234.56", "en-US", "1234.56")]
    [InlineData("1.234,56", "de-DE", "1234.56")]
    [InlineData("1 234,56", "fr-FR", "1234.56")]
    [InlineData("$50.00", "en-US", "50")]
    [InlineData("50 €", "fr-FR", "50")]
    [InlineData("-5", "en-US", "-5")]
    public void TryParseAmount_ReadsWhatTheOwnerTyped(string text, string culture, string expected)
    {
        Assert.True(ReviewFieldParser.TryParseAmount(text, new CultureInfo(culture), out var value));
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("abc")]
    [InlineData("1.2.3,4.5")]
    public void TryParseAmount_TextWithNoClearNumber_IsRefused(string? text)
    {
        Assert.False(ReviewFieldParser.TryParseAmount(text, new CultureInfo("en-US"), out _));
    }

    [Theory]
    [InlineData("Mar 11, 2026", "fr-FR", 2026, 3, 11)]
    [InlineData("03/11/2026", "en-GB", 2026, 11, 3)]
    [InlineData("03/11/2026", "en-US", 2026, 3, 11)]
    [InlineData("13/11/2026", "en-GB", 2026, 11, 13)]
    [InlineData("2026-11-03", "en-US", 2026, 11, 3)]
    public void TryParseDate_ReadsTheDateTheWayTheOwnerWritesIt(string text, string culture, int year, int month, int day)
    {
        Assert.True(ReviewFieldParser.TryParseDate(text, new CultureInfo(culture), out var value));
        Assert.Equal(new DateTime(year, month, day), value.Date);
    }

    [Theory]
    [InlineData("13/11/2026")]
    [InlineData("")]
    [InlineData("soon")]
    public void TryParseDate_ADateItCannotRead_IsRefused(string text)
    {
        Assert.False(ReviewFieldParser.TryParseDate(text, new CultureInfo("en-US"), out _));
    }
}
