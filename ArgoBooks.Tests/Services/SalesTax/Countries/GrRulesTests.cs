using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

// Every expected value is read from AADE (Basic VAT rates, Submission of VAT returns, Special VAT schemes, cross-border small business regime), gov.gr Basic VAT rates, the EC SME rules page for Greece and Your Europe cross-border VAT, or worked by hand from them.
public class GrRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("GR");

    private static decimal Tax(string partId, decimal amount, DateTime date) =>
        Math.Round(amount * Rules.Part(partId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero);

    [Fact]
    public void FileBasics()
    {
        Assert.Equal("GR", Rules.Country);
        Assert.Equal("EU", Rules.MemberOf);
        Assert.Equal("EUR", Rules.Currency);
        Assert.True(Rules.ReviewBy <= new DateTime(2027, 12, 25));
    }

    [Fact]
    public void StandardSale_24Percent_AadeBasicVatRates()
    {
        TaxCodeRule code = Rules.Code("standard")!;

        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.True(code.IsDefault);
        Assert.Equal("gr-vat", Assert.Single(code.Parts).PartId);
        Assert.Equal(24.00m, Tax("gr-vat", 100.00m, new DateTime(2027, 2, 15)));
        Assert.Equal(4.80m, Tax("gr-vat", 19.99m, new DateTime(2027, 2, 15))); // 19.99 x 24% = 4.7976
    }

    [Fact]
    public void ReducedRates_13And6Percent_AadeBasicVatRates()
    {
        Assert.Equal(26.00m, Tax("gr-vat-13", 200.00m, new DateTime(2027, 2, 15)));
        Assert.Equal(9.00m, Tax("gr-vat-6", 150.00m, new DateTime(2027, 2, 15)));
    }

    [Fact]
    public void IslandRates_17_9And4Percent_AadeBasicVatRates()
    {
        // The islands the AADE page lists: the three rates cut by 30%; code names omit island names
        Assert.Equal(17.00m, Tax("gr-vat-island", 100.00m, new DateTime(2027, 2, 15)));
        Assert.Equal(9.00m, Tax("gr-vat-13-island", 100.00m, new DateTime(2027, 2, 15)));
        Assert.Equal(10.00m, Tax("gr-vat-6-island", 250.00m, new DateTime(2027, 2, 15)));
        Assert.Equal("gr-vat-island", Assert.Single(Rules.Code("standard-islands")!.Parts).PartId);
        Assert.Equal("gr-vat-13-island", Assert.Single(Rules.Code("reduced-13-islands")!.Parts).PartId);
        Assert.Equal("gr-vat-6-island", Assert.Single(Rules.Code("reduced-6-islands")!.Parts).PartId);
    }

    [Theory]
    [InlineData("groceries", "gr-vat-13")] // AADE: bread, milk, meat, fish and other basic products at 13%
    [InlineData("restaurantMeals", "gr-vat-13")] // AADE: operation of restaurants, cafes and pastry shops at 13%
    [InlineData("accommodation", "gr-vat-13")] // AADE: stay in tourist accommodation at 13%
    [InlineData("medicine", "gr-vat-6")] // AADE: medicines at 6%
    [InlineData("books", "gr-vat-6")] // AADE: books at 6%
    [InlineData("newspapers", "gr-vat-6")] // AADE: newspapers and magazines at 6%
    public void ProductKinds_UseTheRateAadeLists(string kind, string partId)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == kind && c.ForSales);

        Assert.Equal(partId, Assert.Single(code.Parts).PartId);
    }

    [Fact]
    public void ZeroExemptAndNoneCodes()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("exempt")!.Treatment);
        Assert.Equal(TaxTreatment.OutOfScope, Rules.Code("none")!.Treatment);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("export")!.Treatment); // Your Europe: goods and services to customers outside the EU carry no VAT
    }

    [Fact]
    public void Rates_StartOn1June2016_AadeBasicVatRates()
    {
        Assert.Null(Rules.Part("gr-vat")!.PercentOn(new DateTime(2016, 5, 31))); // AADE: 24% in force since 1/6/2016
        Assert.Equal(24m, Rules.Part("gr-vat")!.PercentOn(new DateTime(2016, 6, 1)));
        Assert.Equal(24m, Rules.Part("gr-vat")!.PercentOn(new DateTime(2027, 1, 1)));
        Assert.Equal(13m, Rules.Part("gr-vat-13")!.PercentOn(new DateTime(2027, 1, 1)));
        Assert.Equal(6m, Rules.Part("gr-vat-6")!.PercentOn(new DateTime(2027, 1, 1)));
    }

    [Fact]
    public void ReverseCharge_ServiceFromAbroad_YourEurope()
    {
        TaxCodeRule purchase = Rules.Code("reverse-charge-purchase")!;

        Assert.Equal(TaxTreatment.ReverseCharge, purchase.Treatment);
        Assert.False(purchase.ForSales);
        Assert.Equal("gr-vat", Assert.Single(purchase.Parts).PartId);
        Assert.Equal(240.00m, Tax("gr-vat", 1000.00m, new DateTime(2027, 3, 1))); // 1,000 x 24%: the buyer declares VAT at the rate in its own country
        Assert.Equal("reverse-charge-purchase", Rules.PlaceOfSupply.ImportedServicesCode);
    }

    [Fact]
    public void ReverseCharge_SaleSide_ServiceToBusinessInAnotherCountry_YourEurope()
    {
        TaxCodeRule sale = Rules.Code("reverse-charge-sale")!;

        Assert.Equal(TaxTreatment.ZeroRated, sale.Treatment); // the seller usually charges no VAT; the customer accounts for it
        Assert.False(sale.ForPurchases);
        Assert.Equal("reverse-charge-sale", Rules.PlaceOfSupply.BusinessServicesAbroadCode);
    }

    [Fact]
    public void PlaceOfSupply_GeneralRules()
    {
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, Rules.PlaceOfSupply.Services); // Your Europe: services to a business are taxed where the business is
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);
    }

    [Fact]
    public void CashBasis_Allowed_NoFlatSchemes()
    {
        FilingMethodRule regular = Assert.Single(Rules.FilingMethods, m => m.Kind == FilingMethodKind.Regular); // the flat schemes name no rate

        Assert.Equal(FilingMethodKind.Regular, regular.Kind);
        Assert.True(regular.IsDefault);
        Assert.True(regular.CashBasisAllowed); // EC SME page: it is possible to opt for the special scheme for cash accounting
    }

    [Fact]
    public void Frequencies_MonthlyOrQuarterly_AadeSubmissionOfVatReturns()
    {
        TaxAgencyRule agency = Rules.Agency("gr-aade")!;

        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Monthly, agency.DefaultFrequency); // monthly for double-entry books
        Assert.Equal("EUR", agency.Currency);
    }

    [Theory]
    [InlineData(SalesTaxFrequency.Monthly, 2027, 2, 28, 2027, 3, 31)] // AADE: the last working day of the next month; 31 Mar 2027 is a Wednesday
    [InlineData(SalesTaxFrequency.Monthly, 2027, 4, 30, 2027, 5, 31)] // 31 May 2027 is a Monday
    [InlineData(SalesTaxFrequency.Monthly, 2027, 10, 31, 2027, 11, 30)] // 30 Nov 2027 is a Tuesday
    [InlineData(SalesTaxFrequency.Quarterly, 2027, 12, 31, 2028, 1, 31)] // quarterly for single-entry books; 31 Jan 2028 is a Monday
    public void DueDates_LastDayOfTheNextMonth(SalesTaxFrequency frequency, int y, int m, int d, int dy, int dm, int dd)
    {
        Assert.Equal(new DateTime(dy, dm, dd), SalesTaxDueDates.For(Rules, "gr-aade", new DateTime(y, m, d), frequency));
    }

    [Fact]
    public void Thresholds_SmallBusinessLimit_AadeSpecialVatSchemes()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal(10000m, threshold.Amount); // AADE: the limit is EUR 10,000 and passing it moves the business to normal VAT
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
        Assert.Null(threshold.Region);
        Assert.Equal("EUR", threshold.Currency);
        Assert.Equal("gr-aade", threshold.AgencyId);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }

    [Theory(DisplayName = "VAT Directive art. 132(1)(b), (c), (i), (j) and 135(1)(a) to (g) and (l): health care, education, financial services, insurance and residential letting are exempt")]
    [InlineData("healthcare")]
    [InlineData("education")]
    [InlineData("financialServices")]
    [InlineData("insurance")]
    [InlineData("residentialRent")]
    public void ExemptKinds_HaveAnExemptCode(string kind)
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.ProductKind == kind && c.ForSales);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
    }

    [Fact(DisplayName = "Directive 98/6/EC art. 2(a): the selling price shown to consumers is the final price including VAT")]
    public void PricesIncludeTax()
    {
        Assert.True(Rules.PricesIncludeTax);
    }

    [Fact(DisplayName = "Law 5057/2023: accessibility works at 4%, 3% on the islands with reduced rates")]
    public void AccessibilityWorks()
    {
        Assert.Equal(4.00m, Tax("gr-vat-4", 100.00m, new DateTime(2027, 2, 15)));
        Assert.Equal(3.00m, Tax("gr-vat-4-island", 100.00m, new DateTime(2027, 2, 15)));
        Assert.Equal(TaxTreatment.Reduced, Rules.Code("accessibility-works")!.Treatment);
        Assert.Equal(TaxTreatment.Reduced, Rules.Code("accessibility-works-islands")!.Treatment);
    }

    [Theory(DisplayName = "The 13% and 6% codes are reduced treatments")]
    [InlineData("reduced-13")]
    [InlineData("reduced-6")]
    [InlineData("medicine")]
    [InlineData("books")]
    [InlineData("accommodation")]
    public void ReducedCodes(string codeId)
    {
        Assert.Equal(TaxTreatment.Reduced, Rules.Code(codeId)!.Treatment);
    }

    [Fact(DisplayName = "Small business exemption: sales up to EUR 10,000 last year (VAT Code art. 39)")]
    public void SmallBusinessMethod()
    {
        FilingMethodRule method = Rules.FilingMethods.Single(m => m.Id == "small-business");
        Assert.Equal(FilingMethodKind.PercentOfSales, method.Kind);
        Assert.Contains("10,000", Assert.Single(method.Rates).Name);
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("small-business")!.Treatment);
    }
}
