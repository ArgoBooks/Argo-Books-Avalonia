using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class IdRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("ID");

    private static decimal Tax(string codeId, decimal amount, DateTime date) =>
        Rules.Code(codeId)!.Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));

    // PMK 131/2024 Pasal 3: 12% on an other value of 11/12 of the price, so 11% of 1,000,000 is 110,000.
    [Fact]
    public void StandardSale_TwelvePercentOnElevenTwelfths()
    {
        TaxCodeRule standard = Rules.Code("standard")!;

        Assert.True(standard.IsDefault);
        Assert.Equal(110000.00m, Tax("standard", 1000000.00m, new DateTime(2027, 2, 15)));
    }

    // PMK 131/2024 Pasal 2: luxury goods taxed with PPnBM pay 12% on the full price.
    [Fact]
    public void LuxurySale_TwelvePercentOnTheFullPrice()
    {
        Assert.Equal(120000.00m, Tax("luxury", 1000000.00m, new DateTime(2027, 2, 15)));
        Assert.False(Rules.Code("luxury")!.IsDefault);
    }

    // UU HPP: 11% from 1 April 2022.
    [Fact]
    public void ElevenPercentSince1April2022()
    {
        TaxPartRule ppn = Rules.Part("id-ppn")!;

        Assert.Null(ppn.PercentOn(new DateTime(2022, 3, 31)));
        Assert.Equal(11m, ppn.PercentOn(new DateTime(2022, 4, 1)));
        Assert.Equal(11m, ppn.PercentOn(new DateTime(2027, 2, 15)));
    }

    [Fact]
    public void ExportsAreZeroRated_AndImportedServicesSelfAssessed()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("export")!.Treatment);
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);
        Assert.Equal(TaxTreatment.ReverseCharge, Rules.Code("reverse-charge-purchase")!.Treatment);
        Assert.Equal("reverse-charge-purchase", Rules.PlaceOfSupply.ImportedServicesCode);
    }

    // DJP Coretaxpedia: PPN is paid and the SPT Masa PPN filed by the end of the following month.
    [Fact]
    public void MonthlyReturn_DueAtTheEndOfTheNextMonth()
    {
        TaxAgencyRule djp = Rules.Agency("id-djp")!;

        Assert.Equal(new[] { SalesTaxFrequency.Monthly }, djp.Frequencies);
        Assert.Equal(new DateTime(2027, 2, 28), SalesTaxDueDates.For(Rules, "id-djp", new DateTime(2027, 1, 31), SalesTaxFrequency.Monthly));
        Assert.Equal(new DateTime(2027, 4, 30), SalesTaxDueDates.For(Rules, "id-djp", new DateTime(2027, 3, 31), SalesTaxFrequency.Monthly));
    }

    // PMK 197/2013: a small business is one with turnover up to IDR 4.8 billion in a tax year.
    [Fact]
    public void RegistrationThreshold()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal(4_800_000_000m, threshold.Amount);
        Assert.Equal("IDR", threshold.Currency);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
