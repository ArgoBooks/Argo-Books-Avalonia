using System.Globalization;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class BeRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("BE");

    private static readonly DateTime Sale = new(2027, 2, 15);

    private static decimal Tax(string codeId, decimal amount, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"BE has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    [Fact]
    public void FileBasics()
    {
        Assert.Equal("EU", Rules.MemberOf);
        Assert.Equal("EUR", Rules.Currency);
        Assert.Equal(new DateTime(2026, 12, 25), Rules.CheckedOn);
        Assert.True(Rules.PricesIncludeTax);
        Assert.NotEmpty(Rules.Sources);
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }

    [Theory(DisplayName = "Rates: VAT Code art. 37 and Royal Decree 20, 21 / 12 / 6")]
    [InlineData("standard", 21)]
    [InlineData("intermediate", 12)]
    [InlineData("reduced", 6)]
    [InlineData("groceries", 6)]
    [InlineData("restaurant-meals", 12)]
    [InlineData("books", 6)]
    [InlineData("medicine", 6)]
    [InlineData("passenger-transport", 6)]
    public void Rates(string codeId, decimal percent)
    {
        Assert.Equal(percent, Tax(codeId, 100m, Sale));
    }

    [Fact(DisplayName = "Standard rate by hand: 19.99 x 21% = 4.1979, rounds to 4.20")]
    public void Standard_ByHand()
    {
        Assert.Equal(4.20m, Tax("standard", 19.99m, Sale));
        Assert.True(Rules.Code("standard")!.IsDefault);
    }

    [Fact(DisplayName = "Accommodation moves from 6% to 12% on 2026-03-01, plant protection products from 12% to 21%")]
    public void March2026Changes()
    {
        Assert.Equal(6m, Tax("accommodation", 100m, new DateTime(2026, 2, 28)));
        Assert.Equal(12m, Tax("accommodation", 100m, new DateTime(2026, 3, 1)));
        Assert.Equal(12m, Tax("plant-protection", 100m, new DateTime(2026, 2, 28)));
        Assert.Equal(21m, Tax("plant-protection", 100m, new DateTime(2026, 3, 1)));
    }

    [Fact(DisplayName = "Newspapers are zero-rated (Royal Decree 20, table I)")]
    public void Newspapers_ZeroRated()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("newspapers")!.Treatment);
        Assert.Empty(Rules.Code("newspapers")!.Parts);
    }

    [Fact(DisplayName = "Purchases: cars and fuel 50% deductible, meals and entertainment not deductible (VAT Code art. 45)")]
    public void PartlyClaimablePurchases()
    {
        Assert.Equal(0.5m, Rules.Code("vehicles")!.Parts[0].ClaimableShare);
        Assert.Equal(0.5m, Rules.Code("fuel")!.Parts[0].ClaimableShare);
        Assert.Equal(0m, Rules.Code("meals")!.Parts[0].ClaimableShare);
        Assert.Equal(0m, Rules.Code("entertainment")!.Parts[0].ClaimableShare);
    }

    [Theory(DisplayName = "Due dates: monthly by the 20th, moved past a weekend (SPF calendar); quarterly by the 25th")]
    [InlineData(SalesTaxFrequency.Monthly, "2027-01-31", "2027-02-22")]
    [InlineData(SalesTaxFrequency.Monthly, "2027-03-31", "2027-04-20")]
    [InlineData(SalesTaxFrequency.Quarterly, "2027-03-31", "2027-04-25")]
    [InlineData(SalesTaxFrequency.Quarterly, "2027-06-30", "2027-07-25")]
    public void DueDates(SalesTaxFrequency frequency, string periodEnd, string due)
    {
        Assert.Equal(DateTime.Parse(due, CultureInfo.InvariantCulture),
            SalesTaxDueDates.For(Rules, "be-spf", DateTime.Parse(periodEnd, CultureInfo.InvariantCulture), frequency));
    }

    [Theory(DisplayName = "Small business franchise: EUR 25,000 to 2026, then 26,000 in 2027 rising by 1,000 a year to 30,000 from 2031 (DOC 56 1593 art. 24)")]
    [InlineData("2026-12-31", 25000)]
    [InlineData("2027-01-01", 26000)]
    [InlineData("2028-01-01", 27000)]
    [InlineData("2029-01-01", 28000)]
    [InlineData("2030-12-31", 29000)]
    [InlineData("2031-01-01", 30000)]
    [InlineData("2040-06-30", 30000)]
    public void Franchise(string day, int amount)
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);
        Assert.Equal((decimal)amount, threshold.AmountOn(DateTime.Parse(day, CultureInfo.InvariantCulture)));
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);

        FilingMethodRule method = Rules.FilingMethods.Single(m => m.Id == "small-business");
        Assert.Equal(FilingMethodKind.PercentOfSales, method.Kind);
        Assert.Equal("small-business", method.DefaultSalesCode);
        Assert.Equal(0m, Assert.Single(method.Rates).Percent);
    }
}
