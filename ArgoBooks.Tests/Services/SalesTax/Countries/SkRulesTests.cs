using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

// Every expected value is read from the VAT Act 222/2004 Z. z. (Slov-Lex, versions 2024, 2025 and 2027) or worked by hand from its rates.
public class SkRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("SK");

    private static decimal Tax(string partId, decimal amount, DateTime date) =>
        Math.Round(amount * Rules.Part(partId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero);

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("sk-fs")!.Due.Single(d => d.Frequency == frequency);
        return rule.Rule == DueRule.DaysAfterEnd ? periodEnd.AddDays(rule.Days!.Value) : throw new InvalidOperationException("Slovak returns are due a number of days after the period.");
    }

    [Fact]
    public void FileBasics()
    {
        Assert.Equal("SK", Rules.Country);
        Assert.Equal("EU", Rules.MemberOf);
        Assert.Equal("EUR", Rules.Currency);
        Assert.True(Rules.PricesIncludeTax); // Prices Act 18/1996 section 2(3): the price includes VAT
        Assert.True(Rules.ReviewBy <= new DateTime(2027, 12, 21));
    }

    [Fact]
    public void StandardSale_23Percent_Section27_1()
    {
        TaxCodeRule code = Rules.Code("standard")!;

        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.True(code.IsDefault);
        Assert.Equal("sk-vat", Assert.Single(code.Parts).PartId);
        Assert.Equal(23.00m, Tax("sk-vat", 100.00m, new DateTime(2027, 2, 15)));
        Assert.Equal(4.60m, Tax("sk-vat", 19.99m, new DateTime(2027, 2, 15))); // 19.99 x 23% = 4.5977
    }

    [Fact]
    public void ReducedSales_19And5Percent_Section27_2And3()
    {
        Assert.Equal(38.00m, Tax("sk-vat-19", 200.00m, new DateTime(2027, 2, 15)));
        Assert.Equal(10.00m, Tax("sk-vat-5", 200.00m, new DateTime(2027, 2, 15)));
        Assert.Equal("sk-vat-19", Assert.Single(Rules.Code("reduced-19")!.Parts).PartId);
        Assert.Equal("sk-vat-5", Assert.Single(Rules.Code("reduced-5")!.Parts).PartId);
    }

    [Theory]
    [InlineData("groceries", "sk-vat-19")] // Annex 7 point 1
    [InlineData("books", "sk-vat-5")] // Annex 7 point 3
    [InlineData("newspapers", "sk-vat-5")] // Annex 7 point 3
    [InlineData("medicine", "sk-vat-5")] // Annex 7 point 3
    [InlineData("accommodation", "sk-vat-5")] // Annex 7a point 2, CPA 55
    [InlineData("restaurantMeals", "sk-vat-5")] // Annex 7a point 2, CPA 56
    public void ProductKinds_UseTheReducedRateOfTheirAnnex(string kind, string partId)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == kind && c.ForSales);

        Assert.Equal(partId, Assert.Single(code.Parts).PartId);
    }

    [Theory]
    [InlineData("insurance")] // section 37
    [InlineData("financialServices")] // section 39
    [InlineData("healthcare")] // section 29
    [InlineData("education")] // section 31
    public void ProductKinds_ExemptSections(string kind)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == kind && c.ForSales);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
    }

    [Fact]
    public void ZeroExemptAndNoneCodes()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("exempt")!.Treatment);
        Assert.Equal(TaxTreatment.OutOfScope, Rules.Code("none")!.Treatment);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("export")!.Treatment); // section 47
    }

    [Fact]
    public void RateChange_StandardFrom2025_Section27_1()
    {
        Assert.Equal(20m, Rules.Part("sk-vat")!.PercentOn(new DateTime(2024, 12, 31)));
        Assert.Equal(23m, Rules.Part("sk-vat")!.PercentOn(new DateTime(2025, 1, 1)));
        Assert.Equal(20.00m, Tax("sk-vat", 100.00m, new DateTime(2024, 12, 31)));
        Assert.Equal(23.00m, Tax("sk-vat", 100.00m, new DateTime(2025, 1, 1)));
    }

    [Fact]
    public void RateChange_ReducedRatesFrom2025_Section27_2And3()
    {
        Assert.Equal(10m, Rules.Part("sk-vat-19")!.PercentOn(new DateTime(2024, 12, 31)));
        Assert.Equal(19m, Rules.Part("sk-vat-19")!.PercentOn(new DateTime(2025, 1, 1)));
        Assert.Equal(10m, Rules.Part("sk-vat-5")!.PercentOn(new DateTime(2024, 12, 31)));
        Assert.Equal(5m, Rules.Part("sk-vat-5")!.PercentOn(new DateTime(2025, 1, 1)));
    }

    [Fact]
    public void Meals_NothingClaimable_Section49_7a()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == "meals");

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal("sk-vat-5", part.PartId); // restaurant food is at 5%, Annex 7a point 2
        Assert.Equal(0m, part.ClaimableShare);
    }

    [Fact]
    public void Entertainment_NothingClaimable_Section49_7a()
    {
        CodePartRule part = Assert.Single(Rules.Codes.Single(c => c.PurchaseKind == "entertainment").Parts);

        Assert.Equal("sk-vat", part.PartId);
        Assert.Equal(0m, part.ClaimableShare);
    }

    [Theory]
    [InlineData("vehicles")]
    [InlineData("fuel")]
    public void CarsAndTheirFuel_HalfClaimable_Section85n(string kind)
    {
        CodePartRule part = Assert.Single(Rules.Codes.Single(c => c.PurchaseKind == kind).Parts);

        Assert.Equal("sk-vat", part.PartId);
        Assert.Equal(0.5m, part.ClaimableShare);
    }

    [Fact]
    public void ReverseCharge_ServiceFromAbroad_Section69_2And3()
    {
        TaxCodeRule purchase = Rules.Code("reverse-charge-purchase")!;

        Assert.Equal(TaxTreatment.ReverseCharge, purchase.Treatment);
        Assert.False(purchase.ForSales);
        Assert.Equal("sk-vat", Assert.Single(purchase.Parts).PartId);
        Assert.Equal(230.00m, Tax("sk-vat", 1000.00m, new DateTime(2027, 3, 1))); // 1,000 x 23%
        Assert.Equal("reverse-charge-purchase", Rules.PlaceOfSupply.ImportedServicesCode);
    }

    [Fact]
    public void ReverseCharge_SaleSideNote_Section69_16()
    {
        TaxCodeRule sale = Rules.Code("reverse-charge-sale")!;

        Assert.Equal(TaxTreatment.ZeroRated, sale.Treatment);
        Assert.False(sale.ForPurchases);
        Assert.Contains("prenesenie daňovej povinnosti", sale.InvoiceNote);
        Assert.Equal("reverse-charge-sale", Rules.PlaceOfSupply.BusinessServicesAbroadCode);
    }

    [Fact]
    public void PlaceOfSupply_Sections13And15And16()
    {
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, Rules.PlaceOfSupply.Services);
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);
        Assert.Equal(ForeignSellerRule.Owed, Rules.ForeignSellers!.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, Rules.ForeignSellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, Rules.ForeignSellers.ServicesToBusinesses);
    }

    [Fact]
    public void CashBasis_AllowedUnderSection68d_NoFlatSchemes()
    {
        FilingMethodRule regular = Assert.Single(Rules.FilingMethods);

        Assert.Equal(FilingMethodKind.Regular, regular.Kind);
        Assert.True(regular.IsDefault);
        Assert.True(regular.CashBasisAllowed);
    }

    [Fact]
    public void Frequencies_MonthlyOrQuarterly_Section77()
    {
        TaxAgencyRule agency = Rules.Agency("sk-fs")!;

        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Monthly, agency.DefaultFrequency);
        Assert.Equal("EUR", agency.Currency);
    }

    [Fact]
    public void DueDates_25DaysAfterThePeriod_Section78_2()
    {
        Assert.Equal(new DateTime(2027, 2, 25), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 3, 25), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 2, 28)));
        Assert.Equal(new DateTime(2027, 4, 25), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 7, 25), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2027, 1, 25), Due(SalesTaxFrequency.Quarterly, new DateTime(2026, 12, 31)));
    }

    [Fact]
    public void Thresholds_Section4And5()
    {
        Assert.Equal(50000m, Rules.Thresholds[0].Amount);
        Assert.Equal(ThresholdRule.CalendarYear, Rules.Thresholds[0].Basis);
        Assert.Null(Rules.Thresholds[0].Region);
        Assert.Equal("EUR", Rules.Thresholds[0].Currency);
        Assert.Contains(Rules.Thresholds, t => t.Amount == 62500m && t.Basis == ThresholdRule.CalendarYear);
        Assert.Contains(Rules.Thresholds, t => t.Amount == 0m); // a foreign seller registers on its first taxable sale
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }

    [Fact(DisplayName = "Zákon 222/2004 § 38 ods. 3: the letting of immovable property is exempt")]
    public void ResidentialRent_IsExempt()
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.ProductKind == "residentialRent");

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
    }
}
