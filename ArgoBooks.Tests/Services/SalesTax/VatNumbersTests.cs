using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax;

public class VatNumbersTests
{
    [Theory(DisplayName = "VAT Directive art. 215: a VAT number carries its member's ISO prefix, EL for Greece")]
    [InlineData("FR", "FR12345678901", true)]
    [InlineData("FR", "fr 123 456 789 01", true)]
    [InlineData("DE", "123456789", true)]
    [InlineData("AT", "ATU12345678", true)]
    [InlineData("NL", "NL123456789B01", true)]
    [InlineData("GR", "EL123456789", true)]
    [InlineData("GR", "GR123456789", true)]
    [InlineData("BE", "BE 0123.456.789", true)]
    [InlineData("FR", "DE123456789", false)]
    [InlineData("FR", "n/a", false)]
    [InlineData("FR", "pending", false)]
    [InlineData("FR", "", false)]
    [InlineData("FR", null, false)]
    [InlineData("IT", "IT1234567890123456", false)]
    public void CouldBeFrom(string country, string? number, bool expected)
    {
        Assert.Equal(expected, VatNumbers.CouldBeFrom(country, number));
    }
}
