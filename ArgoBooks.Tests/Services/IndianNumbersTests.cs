using System.Globalization;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class IndianNumbersTests
{
    [Theory]
    [InlineData(12345678.5, "₹1,23,45,678.50")]
    [InlineData(100000, "₹1,00,000.00")]
    [InlineData(42480, "₹42,480.00")]
    [InlineData(999.99, "₹999.99")]
    [InlineData(-1200, "-₹1,200.00")]
    [InlineData(-0.001, "₹0.00")]
    public void Rupees_GroupInLakhsAndCrores(decimal amount, string expected)
    {
        Assert.Equal(expected, CurrencyInfo.FormatAmount(amount, "INR"));
    }

    [Fact]
    public void Rupees_WithoutDecimals_GroupInLakhs()
    {
        Assert.Equal("₹1,27,742", MoneyFormat.Format(127742.4m, "INR", "₹", 0));
    }

    [Theory]
    [InlineData(486000, "4,86,000.00")]
    [InlineData(-18000, "-18,000.00")]
    [InlineData(24000000, "2,40,00,000.00")]
    public void RupeeNumbers_HaveNoSymbol(decimal amount, string expected)
    {
        Assert.Equal(expected, MoneyFormat.Number(amount, "INR"));
    }

    [Fact]
    public void OtherCurrencies_KeepThousandsGrouping()
    {
        Assert.Equal("$12,345,678.50", CurrencyInfo.FormatAmount(12345678.5m, "USD"));
        Assert.Equal("4,860,000.00", MoneyFormat.Number(4860000m, "USD"));
        Assert.Equal("$12,500.00", MoneyFormat.Format(12500m, "$", 2));
    }

    [Theory]
    [InlineData("hi-IN")]
    [InlineData("ur-IN")]
    [InlineData("mr-IN")]
    [InlineData("de-DE")]
    public void Rupees_LookTheSameWhateverTheComputersLanguage(string culture)
    {
        string result = "";
        var thread = new Thread(() =>
        {
            Thread.CurrentThread.CurrentCulture = new CultureInfo(culture);
            result = CurrencyInfo.FormatAmount(12345678.5m, "INR");
        });
        thread.Start();
        thread.Join();

        Assert.Equal("₹1,23,45,678.50", result);
    }

    [Theory]
    [InlineData(42480.00, "Rupees Forty-Two Thousand Four Hundred and Eighty Only")]
    [InlineData(120000.50, "Rupees One Lakh Twenty Thousand and Fifty Paise Only")]
    [InlineData(25000000.00, "Rupees Two Crore Fifty Lakh Only")]
    [InlineData(1000000000000, "Rupees One Lakh Crore Only")]
    [InlineData(1250000000, "Rupees One Hundred and Twenty-Five Crore Only")]
    [InlineData(1005, "Rupees One Thousand Five Only")]
    [InlineData(17498, "Rupees Seventeen Thousand Four Hundred and Ninety-Eight Only")]
    [InlineData(0.75, "Seventy-Five Paise Only")]
    [InlineData(0, "Rupees Zero Only")]
    [InlineData(99.999, "Rupees One Hundred Only")]
    [InlineData(-21240, "Minus Rupees Twenty-One Thousand Two Hundred and Forty Only")]
    public void InWords_UsesTheIndianSystem(decimal amount, string expected)
    {
        Assert.Equal(expected, IndianNumbers.InWords(amount));
    }

    [Theory]
    [InlineData(850, "₹850")]
    [InlineData(45000, "₹45K")]
    [InlineData(250000, "₹2.5L")]
    [InlineData(18640000, "₹1.86Cr")]
    [InlineData(99999, "₹1L")]
    [InlineData(9999999, "₹1Cr")]
    [InlineData(-127742, "-₹1.28L")]
    public void Short_UsesLakhsAndCrores(decimal amount, string expected)
    {
        Assert.Equal(expected, IndianNumbers.Short(amount));
    }
}
