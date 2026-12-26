using System.Globalization;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class CyRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("CY");

    private static readonly DateTime Sale = new(2027, 2, 15);

    private static decimal Tax(string codeId, decimal amount, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"CY has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    [Fact]
    public void FileBasics()
    {
        Assert.Equal("EU", Rules.MemberOf);
        Assert.Equal("EUR", Rules.Currency);
        Assert.Equal(new DateTime(2026, 12, 25), Rules.CheckedOn);
        Assert.NotEmpty(Rules.Sources);
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }

    [Theory(DisplayName = "Rates: 19 / 9 / 5 / 3 (EC SME page and firm summaries)")]
    [InlineData("standard", 19)]
    [InlineData("restaurant-meals", 9)]
    [InlineData("accommodation", 9)]
    [InlineData("passenger-transport", 9)]
    [InlineData("groceries", 5)]
    [InlineData("medicine", 5)]
    [InlineData("books", 3)]
    [InlineData("newspapers", 3)]
    public void Rates(string codeId, decimal percent)
    {
        Assert.Equal(percent, Tax(codeId, 100m, Sale));
    }

    [Fact(DisplayName = "Standard rate by hand: 33.33 x 19% = 6.3327, rounds to 6.33")]
    public void Standard_ByHand()
    {
        Assert.Equal(6.33m, Tax("standard", 33.33m, Sale));
        Assert.True(Rules.Code("standard")!.IsDefault);
    }

    [Fact(DisplayName = "The 3% rate starts on 2023-07-21")]
    public void ThreePercent_From2023()
    {
        Assert.Null(Rules.Part("cy-vat-3")!.PercentOn(new DateTime(2023, 7, 20)));
        Assert.Equal(3m, Rules.Part("cy-vat-3")!.PercentOn(new DateTime(2023, 7, 21)));
    }

    [Theory(DisplayName = "Quarterly returns due on the 10th day of the second month after the quarter")]
    [InlineData("2027-03-31", "2027-05-10")]
    [InlineData("2027-02-28", "2027-04-10")]
    [InlineData("2027-11-30", "2028-01-10")]
    public void DueDates(string periodEnd, string due)
    {
        TaxAgencyRule agency = Assert.Single(Rules.Agencies);
        Assert.Equal([SalesTaxFrequency.Quarterly], agency.Frequencies);
        Assert.Equal(DateTime.Parse(due, CultureInfo.InvariantCulture),
            SalesTaxDueDates.For(Rules, agency.Id, DateTime.Parse(periodEnd, CultureInfo.InvariantCulture), SalesTaxFrequency.Quarterly));
    }

    [Fact(DisplayName = "Registration threshold EUR 15,600 over the past 12 months; cash accounting by option")]
    public void ThresholdAndCashBasis()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);
        Assert.Equal(15600m, threshold.Amount);
        Assert.Equal(ThresholdRule.Previous12Months, threshold.Basis);
        Assert.True(Assert.Single(Rules.FilingMethods).CashBasisAllowed);
    }

    [Fact(DisplayName = "Saloon cars and entertainment carry no deductible VAT")]
    public void BlockedPurchases()
    {
        Assert.Equal(0m, Rules.Code("vehicles")!.Parts[0].ClaimableShare);
        Assert.Equal(0m, Rules.Code("entertainment")!.Parts[0].ClaimableShare);
    }
}
