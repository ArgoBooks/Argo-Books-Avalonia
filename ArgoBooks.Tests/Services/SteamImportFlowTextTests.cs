using ArgoBooks.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>The question the Steam sync asks before it imports.</summary>
public class SteamImportFlowTextTests
{
    private const string Amounts = "$292.20 in revenue and $83.61 in fees";

    [Fact]
    public void Question_AmountsOnly()
    {
        Assert.Equal("Import your Steam sales: $292.20 in revenue and $83.61 in fees?",
            IntegrationImportFlow.SteamQuestion(Amounts, null, 0, null));
    }

    [Fact]
    public void Question_NoAmounts()
    {
        Assert.Equal("Import your Steam sales?", IntegrationImportFlow.SteamQuestion(null, null, 0, null));
    }

    [Fact]
    public void Question_WithRefundsUpdatedDayAndTax()
    {
        Assert.Equal(
            "Import your Steam sales: $292.20 in revenue and $83.61 in fees?"
            + "\n\nRefunds to record: $12.99"
            + "\n\n1 day already in your books is updated with Steam's latest figures."
            + "\n\nSteam collected $31.40 in sales tax and VAT and pays it to the tax offices itself, so it is not added to your sales.",
            IntegrationImportFlow.SteamQuestion(Amounts, "$12.99", 1, "$31.40"));
    }

    [Fact]
    public void Question_PluralDays()
    {
        Assert.Equal(
            "Import your Steam sales: $292.20 in revenue and $83.61 in fees?"
            + "\n\n3 days already in your books are updated with Steam's latest figures.",
            IntegrationImportFlow.SteamQuestion(Amounts, null, 3, null));
    }
}
