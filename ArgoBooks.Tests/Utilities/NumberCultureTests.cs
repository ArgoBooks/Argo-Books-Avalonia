using System.Globalization;
using ArgoBooks.Utilities;
using Xunit;

namespace ArgoBooks.Tests.Utilities;

/// <summary>
/// A number box takes "." as its decimal point on every computer, so the app reads numbers that
/// way whatever the computer's region, while dates stay in the computer's own format.
/// </summary>
public class NumberCultureTests
{
    [Theory]
    [InlineData("de-DE")]
    [InlineData("fr-CA")]
    [InlineData("es-ES")]
    [InlineData("pt-BR")]
    public void TypedAmount_ReadsTheSameOnAnyComputer(string computer)
    {
        var culture = NumberCulture.For(new CultureInfo(computer));

        Assert.Equal(125.50m, decimal.Parse("125.50", culture));
        Assert.Equal("1,234.50", 1234.5m.ToString("N2", culture));
        Assert.Equal("1500.00", 1500m.ToString("0.00", culture));
    }

    [Fact]
    public void MinusSign_IsTheOneANumberBoxAccepts()
    {
        Assert.Equal(-5m, decimal.Parse("-5", NumberCulture.For(new CultureInfo("sv-SE"))));
    }

    [Fact]
    public void Dates_KeepTheComputersFormat()
    {
        var german = new CultureInfo("de-DE");

        Assert.Equal(german.DateTimeFormat.ShortDatePattern, NumberCulture.For(german).DateTimeFormat.ShortDatePattern);
    }

    [Theory]
    [InlineData("2.7", "2.7")]
    [InlineData("2,7", "2.7")]
    [InlineData("2,7 %", "2.7")]
    [InlineData("0,425", "0.425")]
    public void TypedPercent_TakesALoneCommaAsTheDecimalPoint(string typed, string expected)
    {
        Assert.True(NumberCulture.TryParsePercent(typed, out decimal percent));
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), percent);
    }

    [Theory]
    [InlineData("1,000.5")]
    [InlineData("2.7.1")]
    [InlineData("two")]
    public void TypedPercent_RefusesTwoSeparatorsOrWords(string typed) =>
        Assert.False(NumberCulture.TryParsePercent(typed, out _));

    [Fact]
    public void AnEnglishComputer_SeesNoChange()
    {
        var english = new CultureInfo("en-US");
        var culture = NumberCulture.For(english);

        Assert.Equal((0.85).ToString("P0", english), (0.85).ToString("P0", culture));
        Assert.Equal((-1234.5m).ToString("N2", english), (-1234.5m).ToString("N2", culture));
    }
}
