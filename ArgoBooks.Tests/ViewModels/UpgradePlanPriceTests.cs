using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Each currency's price is written the way the website writes it, whether or not the server says how.</summary>
public class UpgradePlanPriceTests
{
    [Fact]
    public void Euros_PutTheSymbolFirst_AndNameTheCode()
    {
        var price = UpgradePlanPrice.Create("EUR", "€", true, 9, 90, 15, 150);

        Assert.Equal("€", price.SymbolBeforeAmount);
        Assert.Equal("", price.SymbolAfterAmount);
        Assert.Equal("€9", price.Money(9));
        Assert.Equal("€90 EUR", price.MoneyWithCode(90));
        Assert.Equal("7.50", price.PerMonthNumber);
    }

    [Fact]
    public void Zloty_PutsTheSymbolAfter_WhenTheServerSaysSo()
    {
        var price = UpgradePlanPrice.Create("PLN", "zł ", true, 19, 190, 15, 150, symbolAfter: true, codeLabel: "");

        Assert.Equal("", price.SymbolBeforeAmount);
        Assert.Equal("zł", price.SymbolAfterAmount);
        Assert.Equal("19 zł", price.Money(19));
        Assert.Equal("190 zł", price.MoneyWithCode(190));
    }

    [Theory]
    [InlineData("PLN", "zł")]
    [InlineData("SEK", "kr")]
    [InlineData("DKK", "kr")]
    [InlineData("NOK", "kr")]
    [InlineData("ISK", "kr")]
    [InlineData("CZK", "Kč")]
    [InlineData("HUF", "Ft")]
    [InlineData("RON", "lei")]
    public void SymbolAfterCurrencies_AreKnownWithoutTheServer(string currency, string symbol)
    {
        var price = UpgradePlanPrice.Create(currency, symbol, false, 99, 990, 15, 150);

        Assert.True(price.SymbolAfter);
        Assert.Equal("≈ ", price.SymbolBeforeAmount);
        Assert.Equal(symbol, price.SymbolAfterAmount);
        Assert.Equal($"≈ 99 {symbol}", price.Money(99));
        Assert.Equal($"≈ 990 {symbol}", price.MoneyWithCode(990));
    }

    [Theory]
    [InlineData("JPY", "¥", 9800, "817")]
    [InlineData("KRW", "₩", 99000, "8,250")]
    [InlineData("VND", "₫", 990000, "82,500")]
    [InlineData("CLP", "CL$", 59900, "4,992")]
    public void ZeroDecimalCurrencies_ShowThePerMonthFigureInWholeUnits(string currency, string symbol, double yearly, string expected)
    {
        Assert.Equal(expected, UpgradePlanPrice.Create(currency, symbol, true, yearly / 10, yearly, 15, 150).PerMonthNumber);
    }

    [Fact]
    public void ZeroDecimalCurrency_RoundsAServersPerMonthFigureWithCents()
    {
        var price = UpgradePlanPrice.Create("JPY", "¥", true, 980, 9800, 15, 150, yearlyPerMonth: 816.67);

        Assert.Equal("817", price.PerMonthNumber);
        Assert.Equal("¥817", price.Money(816.67));
    }

    [Theory]
    [InlineData("USD", "$", 120, "10")]
    [InlineData("INR", "₹", 3999, "333.25")]
    [InlineData("NGN", "₦", 49000, "4,083")]
    [InlineData("CAD", "$", 150, "12.50")]
    public void ExactPerMonthFigure_ShowsCentsOnlyWhereTheYearDoesNotDivideEvenly(string currency, string symbol, double yearly, string expected)
    {
        Assert.Equal(expected, UpgradePlanPrice.Create(currency, symbol, true, yearly / 10, yearly, 15, 150).PerMonthNumber);
    }

    [Fact]
    public void ServersPerMonthDecimals_Win()
    {
        var price = UpgradePlanPrice.Create("INR", "₹", true, 399, 3999, 15, 150, yearlyPerMonth: 333, perMonthDecimals: 0);

        Assert.Equal("333", price.PerMonthNumber);
    }

    [Fact]
    public void AnEstimate_IsMarked_AndShownInWholeUnits()
    {
        var price = UpgradePlanPrice.Create("USD", "$", false, 11, 113, 15, 150);

        Assert.Equal("≈ $", price.SymbolBeforeAmount);
        Assert.Equal("≈ $11", price.Money(11));
        Assert.Equal("≈ $113 USD", price.MoneyWithCode(113));
        Assert.Equal("9", price.PerMonthNumber);
    }

    [Fact]
    public void ASymbolThatIsTheCode_IsNotFollowedByTheCodeAgain()
    {
        var price = UpgradePlanPrice.Create("CHF", "CHF ", true, 12, 120, 15, 150);

        Assert.Equal("CHF", price.SymbolBeforeAmount);
        Assert.Equal("CHF 12", price.Money(12));
        Assert.Equal("CHF 120", price.MoneyWithCode(120));
    }

    [Fact]
    public void ALetterSymbol_KeepsTheServersSpace()
    {
        var price = UpgradePlanPrice.Create("PKR", "Rs ", true, 999, 9999, 15, 150);

        Assert.Equal("Rs", price.SymbolBeforeAmount);
        Assert.Equal("Rs 999", price.Money(999));
        Assert.Equal("Rs 9,999 PKR", price.MoneyWithCode(9999));
    }

    [Fact]
    public void AMissingSymbol_ComesFromTheCurrencyList()
    {
        Assert.Equal("€9", UpgradePlanPrice.Create("eur", null, true, 9, 90, 15, 150).Money(9));
    }

    [Fact]
    public void Canadian_IsTheCadPriceAsBefore()
    {
        var price = UpgradePlanPrice.Canadian(15, 150);

        Assert.Equal("$15", price.Money(15));
        Assert.Equal("$150 CAD", price.MoneyWithCode(150));
        Assert.Equal("12.50", price.PerMonthNumber);
        Assert.Null(price.TaxNote);
    }
}
