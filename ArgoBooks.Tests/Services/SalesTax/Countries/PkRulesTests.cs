using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class PkRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("PK");

    private static decimal Tax(string codeId, decimal amount, DateTime date) =>
        Rules.Code(codeId)!.Parts.Sum(p =>
            Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("pk-fbr")!.Due.Single(d => d.Frequency == frequency);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        return month.AddDays(rule.Day!.Value - 1);
    }

    [Fact(DisplayName = "Standard sale: 18% of 1,000 is 180 (Sales Tax Act s.3(1), printed p.28)")]
    public void StandardSale() => Assert.Equal(180.00m, Tax("standard", 1000.00m, SaleDate));

    [Fact(DisplayName = "Standard sale of 99.99 at 18% rounds to 18.00 (hand worked from s.3(1))")]
    public void StandardSaleRounding() => Assert.Equal(18.00m, Tax("standard", 99.99m, SaleDate));

    [Fact(DisplayName = "Sale to an unregistered buyer: 18% plus 4% further tax on 1,000 is 220 (s.3(1) and (1A), p.28)")]
    public void FurtherTaxSale()
    {
        Assert.Equal(220.00m, Tax("standard-further", 1000.00m, SaleDate));
        Assert.Equal(2, Rules.Code("standard-further")!.Parts.Count);
    }

    // The Act prints no start date for 18%; 2023-02-23 is the date of the earliest saved edition showing it (old.txt, s.3(1) footnote 146).
    [Fact(DisplayName = "Sales tax is 18% from 2023-02-23, the earliest provable day, and 4% further tax in 2027 (s.3, footnotes 142 and 148)")]
    public void RateHistory()
    {
        Assert.Equal(18m, Rules.Part("pk-sales-tax")!.PercentOn(new DateTime(2023, 2, 23)));
        Assert.Equal(18m, Rules.Part("pk-sales-tax")!.PercentOn(new DateTime(2026, 12, 21)));
        Assert.Equal(4m, Rules.Part("pk-further-tax")!.PercentOn(SaleDate));
    }

    [Fact(DisplayName = "Further tax is 3% the day before 2023-07-01 and 4% on the day (s.3(1A) printed three in the 23 Feb 2023 edition; footnote 148 raised it to four by Finance Act 2023)")]
    public void FurtherTaxRateChange()
    {
        Assert.Equal(3m, Rules.Part("pk-further-tax")!.PercentOn(new DateTime(2023, 6, 30)));
        Assert.Equal(4m, Rules.Part("pk-further-tax")!.PercentOn(new DateTime(2023, 7, 1)));
        Assert.Equal(180.00m + 30.00m, Tax("standard-further", 1000.00m, new DateTime(2023, 6, 30)));
        Assert.Equal(180.00m + 40.00m, Tax("standard-further", 1000.00m, new DateTime(2023, 7, 1)));
    }

    // Retailers outside Tier-1 pay 5% (bill up to Rs 20,000) or 7.5% (above) through the electricity supplier, s.3(9) p.29; the supplier collects it, so no sales code carries it.
    [Fact(DisplayName = "Electricity-bill retailer tax (s.3(9)) and Third and Eighth Schedule rates are not sale codes: only 18% and further tax parts exist besides the tax on services")]
    public void NoElectricityBillOrScheduleRates() =>
        Assert.Equal(new[] { "pk-further-tax", "pk-sales-tax" }, Rules.Parts.Where(p => !p.Id.EndsWith("-services")).Select(p => p.Id).OrderBy(i => i).ToArray());

    [Theory(DisplayName = "Zero-rated and exempt codes carry no tax (s.4 p.34, s.13)")]
    [InlineData("zero", TaxTreatment.ZeroRated)]
    [InlineData("export", TaxTreatment.ZeroRated)]
    [InlineData("exempt", TaxTreatment.Exempt)]
    public void NoTaxCodes(string id, TaxTreatment treatment)
    {
        TaxCodeRule code = Rules.Code(id)!;
        Assert.Equal(treatment, code.Treatment);
        Assert.Empty(code.Parts);
        Assert.Equal(0m, Tax(id, 1000m, SaleDate));
    }

    [Fact(DisplayName = "Vehicles bought: no input tax claimable (s.8(1)(i), p.41)")]
    public void VehiclePurchase()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == "vehicles");
        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal("pk-sales-tax", part.PartId);
        Assert.Equal(0m, part.ClaimableShare);
        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
    }

    [Fact(DisplayName = "Sales tax and further tax are owed to the FBR and a purchase's standard tax is fully claimable (s.8)")]
    public void AgencyAndClaim()
    {
        Assert.Equal("pk-fbr", Rules.Part("pk-sales-tax")!.AgencyId);
        Assert.Equal("pk-fbr", Rules.Part("pk-further-tax")!.AgencyId);
        Assert.Equal(1m, Rules.Part("pk-sales-tax")!.ClaimableShare);
    }

    [Theory(DisplayName = "Provincial sales tax on services: Punjab 16%, Sindh, Khyber Pakhtunkhwa and Balochistan 15%, Islamabad 15% through the FBR")]
    [InlineData("services-pb", "PB", "pk-pra", "160.00")]
    [InlineData("services-sd", "SD", "pk-srb", "150.00")]
    [InlineData("services-kp", "KP", "pk-kpra", "150.00")]
    [InlineData("services-ba", "BA", "pk-bra", "150.00")]
    [InlineData("services-is", "IS", "pk-fbr", "150.00")]
    public void ProvincialServicesTax(string codeId, string region, string agencyId, string tax)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(region, code.Region);
        Assert.Equal(TaxCodeRule.Services, code.Supply);
        Assert.True(code.IsDefault);
        Assert.Equal(agencyId, Rules.Part(Assert.Single(code.Parts).PartId)!.AgencyId);
        Assert.Equal(decimal.Parse(tax, System.Globalization.CultureInfo.InvariantCulture), Tax(codeId, 1000.00m, SaleDate));
    }

    [Fact(DisplayName = "Sindh sales tax on services was 13% from 1 July 2016 and is 15% from 1 July 2024")]
    public void SindhRateHistory()
    {
        TaxPartRule part = Rules.Part("pk-sd-services")!;

        Assert.Equal(13m, part.PercentOn(new DateTime(2024, 6, 30)));
        Assert.Equal(15m, part.PercentOn(new DateTime(2024, 7, 1)));
    }

    [Theory(DisplayName = "Each provincial revenue authority files monthly by the 15th for its own province")]
    [InlineData("pk-pra", "PB")]
    [InlineData("pk-srb", "SD")]
    [InlineData("pk-kpra", "KP")]
    [InlineData("pk-bra", "BA")]
    public void ProvincialAgencies(string agencyId, string region)
    {
        TaxAgencyRule agency = Rules.Agency(agencyId)!;

        Assert.Equal(region, agency.Region);
        Assert.Equal(new DateTime(2027, 2, 15), SalesTaxDueDates.For(Rules, agencyId, new DateTime(2027, 1, 31), SalesTaxFrequency.Monthly));
    }

    [Fact(DisplayName = "No reverse charge and no cash basis: the Act has neither (ss.3, 26)")]
    public void NoReverseChargeOrCashBasis()
    {
        Assert.Null(Rules.PlaceOfSupply.ImportedServicesCode);
        Assert.Null(Rules.PlaceOfSupply.BusinessServicesAbroadCode);
        Assert.All(Rules.FilingMethods, m => Assert.False(m.CashBasisAllowed));
    }

    [Fact(DisplayName = "Place of supply: exports are zero-rated (s.4(a), p.34)")]
    public void PlaceOfSupply()
    {
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
    }

    [Fact(DisplayName = "No turnover registration threshold in the Act (s.14, p.52)")]
    public void NoThreshold() => Assert.Empty(Rules.Thresholds);

    [Fact(DisplayName = "Monthly return for January 2027 is due 15 February 2027 (s.2(9), PDF p.11)")]
    public void DueMonthly() => Assert.Equal(new DateTime(2027, 2, 15), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));

    [Fact(DisplayName = "Quarterly return for Q1 2027 is due 15 April 2027 (s.2(9) and s.26(1) proviso, p.66)")]
    public void DueQuarterly() => Assert.Equal(new DateTime(2027, 4, 15), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));

    [Fact(DisplayName = "Monthly return for December 2027 is due 15 January 2028 (s.2(9), PDF p.11)")]
    public void DueYearEnd() => Assert.Equal(new DateTime(2028, 1, 15), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 12, 31)));

    [Fact]
    public void ValidatorPasses() => Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
}
