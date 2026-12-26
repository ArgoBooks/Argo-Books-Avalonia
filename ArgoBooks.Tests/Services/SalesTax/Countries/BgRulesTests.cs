using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class BgRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("BG");

    private static decimal Tax(string codeId, decimal amount, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"BG has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    [Fact(DisplayName = "Bulgaria is implemented, in euros and in the EU (Regulation (EU) 2025/1409)")]
    public void Implemented()
    {
        Assert.Equal("BG", Rules.Country);
        Assert.Equal("EUR", Rules.Currency);
        Assert.Equal("EU", Rules.MemberOf);
        Assert.True(Rules.PricesIncludeTax);
    }

    [Fact(DisplayName = "Standard sale: 20% of 1,000.00 is 200.00 (Ministry of Innovation and Growth, Your Europe)")]
    public void StandardSale()
    {
        Assert.Equal(200.00m, Tax("standard", 1000.00m, SaleDate));
        Assert.True(Rules.Code("standard")!.IsDefault);
    }

    [Fact(DisplayName = "Hotel accommodation, books and baby products take 9% (Ministry of Innovation and Growth)")]
    public void ReducedRate()
    {
        Assert.Equal(90.00m, Tax("reduced-accommodation", 1000.00m, SaleDate));
        Assert.Equal(90.00m, Tax("reduced-books", 1000.00m, SaleDate));
        Assert.Equal(90.00m, Tax("reduced-baby", 1000.00m, SaleDate));
        Assert.Equal("accommodation", Rules.Code("reduced-accommodation")!.ProductKind);
    }

    [Fact(DisplayName = "Monthly returns are due on the 14th of the next month (Ministry of Innovation and Growth)")]
    public void MonthlyDue()
    {
        Assert.Equal(new DateTime(2027, 2, 14), SalesTaxDueDates.For(Rules, "bg-nra", new DateTime(2027, 1, 31), SalesTaxFrequency.Monthly));
        Assert.Equal(new[] { SalesTaxFrequency.Monthly }, Rules.Agency("bg-nra")!.Frequencies);
    }

    [Theory(DisplayName = "Registration threshold is EUR 51,130 in 2026, 60,000 from 2027, 70,000 from 2028 and 75,000 from 2029 (ZDDS art. 96(7), DV 110/2026)")]
    [InlineData("2026-12-31", 51130)]
    [InlineData("2027-01-01", 60000)]
    [InlineData("2027-12-31", 60000)]
    [InlineData("2028-01-01", 70000)]
    [InlineData("2029-01-01", 75000)]
    public void Threshold(string day, int amount)
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal((decimal)amount, threshold.AmountOn(DateTime.Parse(day, System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal("EUR", threshold.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
    }

    [Fact(DisplayName = "Goods to an EU business take the intra-Community code, which cites the exemption")]
    public void EuSupply()
    {
        Assert.Equal("eu-supply", Rules.PlaceOfSupply.BusinessGoodsInBlocCode);
        Assert.Contains("Article 138", Rules.Code("eu-supply")!.InvoiceNote);
        Assert.Equal(TaxTreatment.ReverseCharge, Rules.Code("reverse-charge-purchase")!.Treatment);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
