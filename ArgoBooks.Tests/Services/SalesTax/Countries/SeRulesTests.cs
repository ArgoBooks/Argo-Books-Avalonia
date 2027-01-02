using System.Globalization;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

// Every expected value comes from Skatteverket's pages and the Mervarde skattelag (2023:200) saved under "Sales tax sources/SE".
public class SeRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("SE");

    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static decimal Rate(string codeId, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"SE has no code {codeId}.");
        return code.Parts.Sum(p => Rules.Part(p.PartId)!.PercentOn(date)!.Value);
    }

    private static decimal Tax(string codeId, decimal amount, DateTime date) =>
        Math.Round(amount * Rate(codeId, date) / 100m, 2, MidpointRounding.AwayFromZero);

    private static DateTime? Due(SalesTaxFrequency frequency, DateTime periodEnd, string? businessType = null) =>
        SalesTaxDueDates.For(Rules, "se-skv", periodEnd, frequency, businessType);

    [Fact]
    public void StandardSale_25Percent()
    {
        // Skatteverket "Momssatser och undantag fran moms": 25 percent on almost all goods and services.
        Assert.Equal(25.00m, Tax("standard", 100.00m, SaleDate));
        Assert.True(Rules.Code("standard")!.IsDefault);
        Assert.Equal(TaxTreatment.Standard, Rules.Code("standard")!.Treatment);
    }

    [Theory(DisplayName = "Food rate changes, Skatteverket momssatser page and ML 2023:200 9 kap (2026:118, 2026:119)")]
    [InlineData("2026-03-31", "12")]
    [InlineData("2026-04-01", "6")]
    [InlineData("2027-12-31", "6")]
    [InlineData("2028-01-01", "12")]
    public void FoodRate_ChangesOnTheLawDates(string date, string percent)
    {
        Assert.Equal(decimal.Parse(percent, CultureInfo.InvariantCulture), Rate("food", DateTime.Parse(date, CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Food_IsTheGroceriesCode()
    {
        TaxCodeRule food = Rules.Code("food")!;

        Assert.Equal("groceries", food.ProductKind);
        Assert.Equal(TaxTreatment.Reduced, food.Treatment);
        Assert.Equal(6.00m, Tax("food", 100.00m, SaleDate));
    }

    [Theory(DisplayName = "Dance admission, Skatteverket momssatser page (25 percent to 30 June 2026, 6 percent from 1 July 2026)")]
    [InlineData("2026-06-30", "25")]
    [InlineData("2026-07-01", "6")]
    public void DanceAdmission_ChangesOnJuly1(string date, string percent)
    {
        Assert.Equal(decimal.Parse(percent, CultureInfo.InvariantCulture), Rate("dance-admission", DateTime.Parse(date, CultureInfo.InvariantCulture)));
    }

    [Theory(DisplayName = "12 percent codes, Skatteverket momssatser page and ML 2023:200 9 kap 4 to 7 par")]
    [InlineData("restaurant", "restaurantMeals")]
    [InlineData("accommodation", "accommodation")]
    [InlineData("repairs", null)]
    [InlineData("art", null)]
    public void TwelvePercentCodes(string codeId, string? productKind)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(12.00m, Tax(codeId, 100.00m, SaleDate));
        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal(productKind, code.ProductKind);
    }

    [Theory(DisplayName = "6 percent codes, Skatteverket momssatser page and ML 2023:200 9 kap 8 to 18 par")]
    [InlineData("books", "books")]
    [InlineData("newspapers", "newspapers")]
    [InlineData("passenger-transport", "passengerTransport")]
    [InlineData("reduced-6", null)]
    public void SixPercentCodes(string codeId, string? productKind)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(6.00m, Tax(codeId, 100.00m, SaleDate));
        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal(productKind, code.ProductKind);
    }

    [Fact]
    public void Alcohol_25Percent()
    {
        // Skatteverket: spritdrycker, vin och starol are 25 percent even in a restaurant.
        TaxCodeRule code = Rules.Code("alcohol")!;

        Assert.Equal("alcohol", code.ProductKind);
        Assert.Equal(25.00m, Tax("alcohol", 100.00m, SaleDate));
    }

    [Fact]
    public void DinnerExample_FoodAt12AndStrongBeerAt25_Owes258()
    {
        // Skatteverket "Avdrag for moms vid representation": 900 food at 12 percent and 600 strong beer at 25 percent is 258 kronor of tax.
        decimal tax = Tax("restaurant", 900.00m, new DateTime(2026, 3, 1)) + Tax("alcohol", 600.00m, new DateTime(2026, 3, 1));

        Assert.Equal(258.00m, tax);
    }

    [Fact]
    public void RepresentationExample_ProportionedDeductionIs154_80()
    {
        // Skatteverket representation page: 540 of food at 12 percent and 360 of strong beer at 25 percent is 154.80 kronor.
        decimal deduction = Tax("restaurant", 540.00m, new DateTime(2026, 3, 1)) + Tax("alcohol", 360.00m, new DateTime(2026, 3, 1));

        Assert.Equal(154.80m, deduction);
    }

    [Fact]
    public void RepresentationExamples_GreenFeeAndFlowersAndFurniture()
    {
        // Skatteverket representation page: greenfee 6 percent on 180 is 10.80, flowers 25 percent on 300 is 75, furniture rent 25 percent on 140 is 35.
        Assert.Equal(10.80m, Tax("reduced-6", 180.00m, SaleDate));
        Assert.Equal(75.00m, Tax("standard", 300.00m, SaleDate));
        Assert.Equal(35.00m, Tax("standard", 140.00m, SaleDate));
    }

    [Fact]
    public void CarBenefitExample_TaxInsideA5000Deduction_Is1000()
    {
        // Skatteverket "Bilar och moms": 5,000 kronor with 25 percent included holds 1,000 kronor of tax, which is 25 / 125.
        decimal rate = Rate("standard", SaleDate);

        Assert.Equal(1000.00m, Math.Round(5000m * rate / (100m + rate), 2, MidpointRounding.AwayFromZero));
    }

    [Fact]
    public void ZeroRatedExempt_AndExport()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("exempt")!.Treatment);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("export")!.Treatment);
        Assert.False(Rules.Code("export")!.ForPurchases);
        Assert.Equal(TaxTreatment.OutOfScope, Rules.Code("none")!.Treatment);
        Assert.Empty(Rules.Code("none")!.Parts);
    }

    [Theory(DisplayName = "Exempt product kinds, Skatteverket momssatser page (sjukvard, bank, forsakring, fastighet)")]
    [InlineData("healthcare")]
    [InlineData("financialServices")]
    [InlineData("insurance")]
    [InlineData("residentialRent")]
    [InlineData("land")]
    public void ExemptProductKinds(string kind)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == kind);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
    }

    [Fact]
    public void Meals_ClaimIsLimitedPerPerson_SoNothingIsClaimedAutomatically()
    {
        // Skatteverket representation page: VAT is deductible only on 300 kronor per person and occasion, so the share can't be a fixed part.
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == "meals");

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.False(code.ForSales);
        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal(0m, part.ClaimableShare);
        Assert.Equal(12.00m, Tax(code.Id, 100.00m, SaleDate));
    }

    [Fact]
    public void Entertainment_TheatreAndGreenFeeAt6Percent_ClaimIsLimitedPerPerson()
    {
        // Skatteverket representation page: teaterbesok and greenfee carry 6 percent and the deductible base is capped at 180 kronor per person.
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == "entertainment");

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal(0m, Assert.Single(code.Parts).ClaimableShare);
        Assert.Equal(6.00m, Tax(code.Id, 100.00m, SaleDate));
    }

    [Fact]
    public void Gifts_ClaimIsLimitedPerPerson()
    {
        // Skatteverket representation page: representationsgavor are deductible on at most 300 kronor per person, and flowers carry 25 percent.
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == "gifts");

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal(0m, Assert.Single(code.Parts).ClaimableShare);
        Assert.Equal(25.00m, Tax(code.Id, 100.00m, SaleDate));
    }

    [Fact]
    public void PassengerCarPurchase_NothingClaimable()
    {
        // Skatteverket "Bilar och moms": you normally may not deduct VAT when buying a personbil.
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == "vehicles");

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(0m, Assert.Single(code.Parts).ClaimableShare);
        Assert.Equal(25.00m, Tax(code.Id, 100.00m, SaleDate));
    }

    [Fact]
    public void PassengerCarRental_HalfClaimable()
    {
        // Skatteverket "Bilar och moms": you may deduct 50 percent of the VAT when you rent a personbil.
        TaxCodeRule code = Rules.Code("car-rental")!;

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(0.5m, Assert.Single(code.Parts).ClaimableShare);
        Assert.Equal(25.00m, Tax("car-rental", 100.00m, SaleDate));
    }

    [Fact]
    public void ReverseCharge_PurchaseOfServicesFromAbroad()
    {
        // Skatteverket "Omvand betalningsskyldighet": the buyer works out the output VAT at the Swedish rate and may deduct it as input VAT.
        TaxCodeRule code = Rules.Code("reverse-charge-purchase")!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal("se-vat-25", Assert.Single(code.Parts).PartId);
        Assert.Equal(25.00m, Tax("reverse-charge-purchase", 100.00m, SaleDate));
        Assert.Equal("reverse-charge-purchase", Rules.PlaceOfSupply.ImportedServicesCode);
    }

    [Fact]
    public void ReverseCharge_SaleToBusinessAbroadCarriesTheInvoiceNote()
    {
        // Skatteverket "Omvand betalningsskyldighet": the seller writes "omvand betalningsskyldighet" on the invoice and charges no VAT.
        TaxCodeRule code = Rules.Code("reverse-charge-sale")!;

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.False(code.ForPurchases);
        Assert.Contains("mvänd betalningsskyldighet", code.InvoiceNote);
        Assert.Equal("reverse-charge-sale", Rules.PlaceOfSupply.BusinessServicesAbroadCode);
    }

    [Fact]
    public void ReverseCharge_DomesticConstructionAndScrap()
    {
        // Skatteverket "Omvand betalningsskyldighet": most construction services between businesses, scrap metal and large phone sales are reverse charge inside Sweden.
        TaxCodeRule sale = Rules.Code("domestic-reverse-charge-sale")!;
        TaxCodeRule purchase = Rules.Code("domestic-reverse-charge-purchase")!;

        Assert.Equal(TaxTreatment.ZeroRated, sale.Treatment);
        Assert.False(sale.ForPurchases);
        Assert.Contains("mvänd betalningsskyldighet", sale.InvoiceNote);
        Assert.Equal(TaxTreatment.ReverseCharge, purchase.Treatment);
        Assert.False(purchase.ForSales);
        Assert.Equal(25.00m, Tax("domestic-reverse-charge-purchase", 100.00m, SaleDate));
    }

    [Fact]
    public void PlaceOfSupply()
    {
        // Skatteverket pages on sales to other EU countries and outside the EU: goods go where the buyer is, services to a business go where the buyer is.
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, Rules.PlaceOfSupply.Services);
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);
        PlaceException digital = Assert.Single(Rules.PlaceOfSupply.Exceptions);
        Assert.Equal("digitalServices", digital.ProductKind);
        Assert.Equal(PlaceOfSupplyRule.Customer, digital.Place);
    }

    [Fact]
    public void ForeignSellers()
    {
        // Skatteverket "Omvand betalningsskyldighet" and the One Stop Shop page: a foreign seller owes Swedish VAT on goods and electronic services to consumers, and a business buyer reverse charges services.
        ForeignSellerRule sellers = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.Owed, sellers.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, sellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, sellers.ServicesToBusinesses);
    }

    [Fact]
    public void ConsumerPricesIncludeVat()
    {
        // Prisinformationslag (2004:347) 2 par: a price is the final price including mervardesskatt.
        Assert.True(Rules.PricesIncludeTax);
        Assert.Equal("SEK", Rules.Currency);
    }

    [Fact]
    public void IsAnEuMember()
    {
        Assert.Equal("EU", Rules.MemberOf);
    }

    [Fact]
    public void RegistrationThreshold_120000Kronor()
    {
        // Skatteverket "Registrera ditt foretag for moms": register when yearly turnover passes 120,000 kronor in the calendar year.
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal("se-skv", threshold.AgencyId);
        Assert.Null(threshold.Region);
        Assert.Equal(120000m, threshold.Amount);
        Assert.Equal("SEK", threshold.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
    }

    [Fact]
    public void Agency_FrequenciesAndCashBasis()
    {
        // Skatteverket "Nar ska jag deklarera moms": year, quarter or month; the bokslutsmetod (cash) is open to turnover up to 3 million kronor.
        TaxAgencyRule agency = Assert.Single(Rules.Agencies);

        Assert.Equal("se-skv", agency.Id);
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.Yearly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Yearly, agency.DefaultFrequency);
        FilingMethodRule method = Assert.Single(Rules.FilingMethods);
        Assert.Equal(FilingMethodKind.Regular, method.Kind);
        Assert.True(method.IsDefault);
        Assert.True(method.CashBasisAllowed);
    }

    [Theory(DisplayName = "Monthly due dates, Skatteverket 'Nar ska jag deklarera moms' (12th of the second month after, 17th in January and August)")]
    [InlineData("2026-11-30", "2027-01-17")]
    [InlineData("2027-01-31", "2027-03-12")]
    [InlineData("2027-03-31", "2027-05-12")]
    [InlineData("2027-06-30", "2027-08-17")]
    [InlineData("2027-07-31", "2027-09-12")]
    [InlineData("2027-12-31", "2028-02-12")]
    public void MonthlyDueDates(string periodEnd, string due)
    {
        Assert.Equal(DateTime.Parse(due, CultureInfo.InvariantCulture), Due(SalesTaxFrequency.Monthly, DateTime.Parse(periodEnd, CultureInfo.InvariantCulture)));
    }

    [Theory(DisplayName = "Quarterly due dates, Skatteverket 'Nar ska jag deklarera moms' (January to March is due 12 May, 17 August for April to June)")]
    [InlineData("2027-03-31", "2027-05-12")]
    [InlineData("2027-06-30", "2027-08-17")]
    [InlineData("2027-09-30", "2027-11-12")]
    [InlineData("2027-12-31", "2028-02-12")]
    public void QuarterlyDueDates(string periodEnd, string due)
    {
        Assert.Equal(DateTime.Parse(due, CultureInfo.InvariantCulture), Due(SalesTaxFrequency.Quarterly, DateTime.Parse(periodEnd, CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void YearlyDueDate_SoleProprietorWithoutEuTradeFilesByMay12()
    {
        // Skatteverket: an enskild naringsidkare without EU trade reports by 12 May the year after the tax year.
        Assert.Equal(new DateTime(2027, 5, 12), Due(SalesTaxFrequency.Yearly, new DateTime(2026, 12, 31), CompanyInfo.SoleProprietorship));
    }

    [Theory(DisplayName = "Yearly due dates for a company filing digitally, Skatteverket 'Nar ska jag deklarera moms' table by financial year end")]
    [InlineData("2026-12-31", "2027-08-17")]
    [InlineData("2027-04-30", "2027-12-12")]
    [InlineData("2027-01-31", "2027-12-12")]
    [InlineData("2027-06-30", "2028-01-17")]
    [InlineData("2027-05-31", "2028-01-17")]
    [InlineData("2027-08-31", "2028-04-12")]
    [InlineData("2027-07-31", "2028-04-12")]
    [InlineData("2027-09-30", "2028-08-17")]
    public void YearlyDueDates_Company(string yearEnd, string due)
    {
        Assert.Equal(DateTime.Parse(due, CultureInfo.InvariantCulture), Due(SalesTaxFrequency.Yearly, DateTime.Parse(yearEnd, CultureInfo.InvariantCulture), "Corporation"));
    }

    [Theory(DisplayName = "Yearly due dates for a partnership, Skatteverket 'Nar ska jag deklarera moms': the 26th of the second month after the period, the 27th in December")]
    [InlineData("2026-12-31", "2027-02-26")]
    [InlineData("2027-06-30", "2027-08-26")]
    [InlineData("2027-10-31", "2027-12-27")]
    [InlineData("2027-03-31", "2027-05-26")]
    public void YearlyDueDates_Partnership(string yearEnd, string due)
    {
        Assert.Equal(DateTime.Parse(due, CultureInfo.InvariantCulture), Due(SalesTaxFrequency.Yearly, DateTime.Parse(yearEnd, CultureInfo.InvariantCulture), "Partnership"));
    }

    [Fact]
    public void NoSimplifiedScheme()
    {
        // Skatteverket describes no flat-rate or small-business scheme for VAT, only the exemption under 120,000 kronor.
        Assert.DoesNotContain(Rules.FilingMethods, m => m.Kind != FilingMethodKind.Regular);
    }

    [Fact]
    public void ReviewDate_IsWithinAYear()
    {
        Assert.Equal(new DateTime(2026, 12, 25), Rules.CheckedOn);
        Assert.Equal(new DateTime(2027, 12, 21), Rules.ReviewBy);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }

    [Fact(DisplayName = "Mervärdesskattelag (2023:200) ch. 10, 15-18 §§: education is exempt")]
    public void Education_IsExempt()
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.ProductKind == "education");

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
    }
}
