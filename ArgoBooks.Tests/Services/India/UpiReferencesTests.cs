using ArgoBooks.Core.Services.India;
using Xunit;

namespace ArgoBooks.Tests.Services.India;

/// <summary>The 12-digit UTR a bank gives every UPI payment, as typed on a payment and as it appears on a statement line.</summary>
public class UpiReferencesTests
{
    [Theory]
    [InlineData("436812045781", "436812045781")]
    [InlineData(" 436812045781 ", "436812045781")]
    [InlineData("4368 1204 5781", "436812045781")]
    [InlineData("4368-1204-5781", "436812045781")]
    public void ATwelveDigitReferenceIsKeptAsItsDigits(string typed, string expected) =>
        Assert.Equal(expected, UpiReferences.Clean(typed));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("43681204578")]
    [InlineData("4368120457812")]
    [InlineData("43681204578A")]
    [InlineData("HDFCN52026122612345678")]
    public void AnythingElseIsNoUtr(string? typed) => Assert.Null(UpiReferences.Clean(typed));

    [Fact]
    public void AStatementLineGivesItsTwelveDigitRunsButNotLongerNumbers()
    {
        var found = UpiReferences.InText("UPI/436812045781/CAFE MOCHA HOSP/cafemocha@okhdfcbank/A/c 50200012345678");

        Assert.Equal(["436812045781"], found);
    }

    [Theory]
    [InlineData("UPI/436812045781/CAFE MOCHA HOSP/cafemocha@okhdfcbank/Payment")]
    [InlineData("UPI-CAFE MOCHA HOSPITALITY-CAFEMOCHA@OKHDFCBANK-HDFC0000001-436812045781-INV 0438")]
    [InlineData("By UPI Cr 436812045781 Cafe Mocha")]
    public void AUpiTransferOnAStatementGivesItsUtr(string description) =>
        Assert.Equal("436812045781", UpiReferences.OfUpiTransfer(description));

    [Theory]
    [InlineData("NEFT CR-HDFC0000123-KOTHARI DEVELOPERS LLP-436812045781")]
    [InlineData("UPI/CAFE MOCHA HOSP/no reference")]
    [InlineData("GROUPIES CAFE 436812045781")]
    public void OtherLinesAreNoUpiTransfer(string description) => Assert.Null(UpiReferences.OfUpiTransfer(description));
}
