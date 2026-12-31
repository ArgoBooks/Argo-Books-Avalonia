using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// Tests for the date format setting: how each setting value maps to a .NET format, and how
/// DateFormatService writes a date with it.
/// </summary>
public class DateFormatServiceTests
{
    private static string InvokeGetDotNetFormat(string userFormat) => DateFormats.ToDotNet(userFormat);

    #region Format with MM/DD/YYYY Tests

    [Fact]
    public void GetDotNetFormat_MMDDYYYY_ReturnsCorrectDotNetFormat()
    {
        var result = InvokeGetDotNetFormat("MM/DD/YYYY");

        Assert.Equal("MM/dd/yyyy", result);
    }

    [Fact]
    public void Format_MMDDYYYY_FormatsDateCorrectly()
    {
        var date = new DateTime(2025, 3, 15);
        var format = InvokeGetDotNetFormat("MM/DD/YYYY");

        var result = date.ToString(format, CultureInfo.InvariantCulture);

        Assert.Equal("03/15/2025", result);
    }

    #endregion

    #region Format with DD/MM/YYYY Tests

    [Fact]
    public void GetDotNetFormat_DDMMYYYY_ReturnsCorrectDotNetFormat()
    {
        var result = InvokeGetDotNetFormat("DD/MM/YYYY");

        Assert.Equal("dd/MM/yyyy", result);
    }

    [Fact]
    public void Format_DDMMYYYY_FormatsDateCorrectly()
    {
        var date = new DateTime(2025, 3, 15);
        var format = InvokeGetDotNetFormat("DD/MM/YYYY");

        var result = date.ToString(format, CultureInfo.InvariantCulture);

        Assert.Equal("15/03/2025", result);
    }

    #endregion

    #region Format with YYYY-MM-DD Tests

    [Fact]
    public void GetDotNetFormat_YYYYMMDD_ReturnsCorrectDotNetFormat()
    {
        var result = InvokeGetDotNetFormat("YYYY-MM-DD");

        Assert.Equal("yyyy-MM-dd", result);
    }

    [Fact]
    public void Format_YYYYMMDD_FormatsDateCorrectly()
    {
        var date = new DateTime(2025, 3, 15);
        var format = InvokeGetDotNetFormat("YYYY-MM-DD");

        var result = date.ToString(format);

        Assert.Equal("2025-03-15", result);
    }

    #endregion

    #region Format with null/unknown Tests

    [Fact]
    public void Format_NullableDate_NullValue_ReturnsEmpty()
    {
        DateTime? date = null;

        var result = DateFormatService.Format(date);

        Assert.Equal(string.Empty, result);
    }

    [Fact]
    public void GetDotNetFormat_UnknownFormat_FallsBackToMMDDYYYY()
    {
        var result = InvokeGetDotNetFormat("UNKNOWN");

        Assert.Equal("MM/dd/yyyy", result);
    }

    [Fact]
    public void GetDotNetFormat_MMMDYYYY_ReturnsCorrectDotNetFormat()
    {
        var result = InvokeGetDotNetFormat("MMM D, YYYY");

        Assert.Equal("MMM d, yyyy", result);
    }

    #endregion

    #region GetCurrentDotNetFormat Tests

    [Fact]
    public void GetDotNetFormat_AllSupportedFormats_ReturnValidDotNetFormats()
    {
        var formats = new[]
        {
            ("MM/DD/YYYY", "MM/dd/yyyy"),
            ("DD/MM/YYYY", "dd/MM/yyyy"),
            ("DD.MM.YYYY", "dd.MM.yyyy"),
            ("YYYY-MM-DD", "yyyy-MM-dd"),
            ("MMM D, YYYY", "MMM d, yyyy")
        };

        foreach (var (input, expected) in formats)
        {
            var result = InvokeGetDotNetFormat(input);
            Assert.Equal(expected, result);
        }
    }

    [Theory]
    [InlineData("MM/DD/YYYY", "MM/dd/yyyy")]
    [InlineData("DD/MM/YYYY", "dd/MM/yyyy")]
    [InlineData("DD.MM.YYYY", "dd.MM.yyyy")]
    [InlineData("YYYY-MM-DD", "yyyy-MM-dd")]
    [InlineData("MMM D, YYYY", "MMM d, yyyy")]
    public void GetDotNetFormat_VariousFormats_ReturnsExpected(string input, string expected)
    {
        var result = InvokeGetDotNetFormat(input);

        Assert.Equal(expected, result);
    }

    #endregion

    #region Culture-independence

    private static T WithCulture<T>(string culture, Func<T> func)
    {
        T result = default!;
        var thread = new Thread(() =>
        {
            Thread.CurrentThread.CurrentCulture = new CultureInfo(culture);
            result = func();
        });
        thread.Start();
        thread.Join();
        return result;
    }

    [Fact]
    public void Format_OnNonUsCulture_KeepsSlashSeparators()
    {
        // The user picks a format like MM/DD/YYYY; the '/' must render literally.
        var date = new DateTime(2025, 5, 1);

        var result = WithCulture("de-DE", () => DateFormatService.Format(date));

        Assert.Equal("05/01/2025", result);
    }

    /// <summary>Reports write table dates through the same setting, so a day-first company sees day-first rows.</summary>
    [Fact]
    public void ADayFirstSetting_KeepsSlashSeparatorsOnAGermanMachine()
    {
        var date = new DateTime(2025, 3, 15);

        var result = WithCulture("de-DE", () => DateFormats.Format(date, "DD/MM/YYYY"));

        Assert.Equal("15/03/2025", result);
    }

    /// <summary>The Czech style writes a day-first date with dots on any machine.</summary>
    [Fact]
    public void ADottedSetting_WritesCzechDates()
    {
        var date = new DateTime(2027, 11, 15);

        var result = WithCulture("en-US", () => DateFormats.Format(date, "DD.MM.YYYY"));

        Assert.Equal("15.11.2027", result);
    }

    #endregion
}
