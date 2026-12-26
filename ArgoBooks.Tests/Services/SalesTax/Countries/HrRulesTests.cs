using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class HrRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("HR");

    private static decimal Tax(string codeId, decimal net, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"HR has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(net * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static TaxCodeRule ProductCode(string kind) => Rules.Codes.Single(c => c.ProductKind == kind);

    private static TaxCodeRule PurchaseCode(string kind) => Rules.Codes.Single(c => c.PurchaseKind == kind);

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("hr-pu")!.Due.Single(d => d.Frequency == frequency);
        Assert.Equal(DueRule.EndOfMonth, rule.Rule);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        return new DateTime(month.Year, month.Month, DateTime.DaysInMonth(month.Year, month.Month));
    }

    // ZPDV Article 38 (1): VAT is charged at 25%.
    [Fact]
    public void StandardSale_25Percent_Article38_1()
    {
        Assert.Equal(25.00m, Tax("standard", 100.00m, SaleDate));
        Assert.Equal(TaxTreatment.Standard, Rules.Code("standard")!.Treatment);
        Assert.True(Rules.Code("standard")!.IsDefault);
    }

    // By hand: 1,234.56 x 25% = 308.64.
    [Fact]
    public void StandardSale_ExactToTheCent()
    {
        Assert.Equal(308.64m, Tax("standard", 1234.56m, SaleDate));
    }

    // By hand: 19.99 x 25% = 4.9975, so 5.00.
    [Fact]
    public void StandardSale_RoundsHalfUp()
    {
        Assert.Equal(5.00m, Tax("standard", 19.99m, SaleDate));
    }

    // ZPDV Article 38 (3) a, l: accommodation and prepared food and drinks served at 13%.
    [Theory]
    [InlineData("accommodation")]
    [InlineData("restaurantMeals")]
    public void ThirteenPercentKinds_Article38_3(string kind)
    {
        TaxCodeRule code = ProductCode(kind);

        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal(13.00m, Tax(code.Id, 100.00m, SaleDate));
    }

    // ZPDV Article 38 (3) b to e: periodicals, children's car seats and nappies, menstrual products, water, electricity, waste collection at 13%.
    [Fact]
    public void ThirteenPercentGeneralCode_Article38_3()
    {
        Assert.Equal(TaxTreatment.Reduced, Rules.Code("reduced-13")!.Treatment);
        Assert.Equal(13.00m, Tax("reduced-13", 100.00m, SaleDate));
        Assert.Equal(26.00m, Tax("reduced-13", 200.00m, SaleDate));
        Assert.Equal(13.00m, Tax("periodicals-13", 100.00m, SaleDate));
    }

    // ZPDV Article 38 (2): 5% on books, daily newspapers, medicines, and the listed foods, tickets, journals, aids and farm inputs.
    [Theory]
    [InlineData("books")]
    [InlineData("newspapers")]
    [InlineData("medicine")]
    public void FivePercentKinds_Article38_2(string kind)
    {
        TaxCodeRule code = ProductCode(kind);

        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal(5.00m, Tax(code.Id, 100.00m, SaleDate));
    }

    [Theory]
    [InlineData("food-5")]
    [InlineData("tickets-5")]
    [InlineData("journals-5")]
    [InlineData("aids-5")]
    [InlineData("farm-5")]
    public void FivePercentCodes_Article38_2(string codeId)
    {
        Assert.Equal(TaxTreatment.Reduced, Rules.Code(codeId)!.Treatment);
        Assert.Equal(5.00m, Tax(codeId, 100.00m, SaleDate));
        Assert.Equal(2.50m, Tax(codeId, 50.00m, SaleDate));
    }

    // ZPDV Article 38 (4): natural gas is 5% until 2027-03-31, and 13% after under Article 38 (3) g. The day before and the day of the change.
    [Theory]
    [InlineData(2027, 3, 31, "5.00")]
    [InlineData(2027, 4, 1, "13.00")]
    [InlineData(2026, 12, 21, "5.00")]
    public void NaturalGas_RateChangeOn1April2027(int year, int month, int day, string expected)
    {
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), Tax("gas", 100.00m, new DateTime(year, month, day)));
        Assert.Equal(TaxTreatment.Reduced, Rules.Code("gas")!.Treatment);
    }

    // ZPDV Article 38 (4): the 5% on gas starts with supplies on 2022-04-01, so nothing before it is in the file.
    [Fact]
    public void NaturalGas_StartsOn1April2022()
    {
        Assert.Null(Rules.Part("hr-vat-gas")!.PercentOn(new DateTime(2022, 3, 31)));
        Assert.Equal(5m, Rules.Part("hr-vat-gas")!.PercentOn(new DateTime(2022, 4, 1)));
    }

    // ZPDV Article 38 (5) with NN 113/22 Article 7 (in force 2022-10-01) and NN 32/26: heating, firewood, pellets, briquettes and chips are 5% to 2027-03-31, then 13%.
    [Theory]
    [InlineData(2022, 10, 1, "5.00")]
    [InlineData(2027, 3, 31, "5.00")]
    [InlineData(2027, 4, 1, "13.00")]
    public void Heating_RateChangeOn1April2027(int year, int month, int day, string expected)
    {
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), Tax("heating", 100.00m, new DateTime(year, month, day)));
    }

    // The names carry the rate, so the change on 2027-04-01 needs no new code.
    [Fact]
    public void RateChangingCodes_NamesShowTheRate()
    {
        Assert.Contains("{rate}", Rules.Code("gas")!.Name);
        Assert.Contains("{rate}", Rules.Code("heating")!.Name);
    }

    // ZPDV Article 38 (6): solar panels supplied and installed on homes and public buildings are 0%, and the supplier keeps the input tax (Article 58 (6)).
    [Fact]
    public void SolarPanels_ZeroRated()
    {
        TaxCodeRule code = Rules.Code("solar")!;

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.Empty(code.Parts);
        Assert.Equal(0m, Tax("solar", 100.00m, SaleDate));
    }

    // ZPDV Article 90 (1) and Article 79 (3): a taxpayer under the small taxpayer scheme charges no VAT and the invoice cites the exemption.
    [Fact]
    public void SmallTaxpayerCode_ExemptWithNote()
    {
        TaxCodeRule code = Rules.Code("small-business")!;

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
        Assert.Contains("članku 90.", code.InvoiceNote);
    }

    // ZPDV Article 40 (1) a to g, l, j, k and Article 39 (1) b, c, i, j: exempt with no input tax claim (Article 58 (4)).
    [Theory]
    [InlineData("financialServices", "članku 40.")]
    [InlineData("insurance", "članku 40.")]
    [InlineData("education", "članku 39.")]
    [InlineData("healthcare", "članku 39.")]
    [InlineData("land", "članku 40.")]
    [InlineData("residentialRent", "članku 40.")]
    public void ExemptKinds_Articles39And40(string kind, string article)
    {
        TaxCodeRule code = ProductCode(kind);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
        Assert.Equal(0m, Tax(code.Id, 100.00m, SaleDate));
        Assert.Contains(article, code.InvoiceNote);
    }

    // ZPDV Article 61 (1): no input tax on representation, which covers hosting and gifts for business partners.
    [Theory]
    [InlineData("meals")]
    [InlineData("entertainment")]
    [InlineData("gifts")]
    public void Representation_NothingClaimable(string kind)
    {
        TaxCodeRule code = PurchaseCode(kind);

        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal(0m, part.ClaimableShare);
        Assert.Equal("hr-vat-25", part.PartId);
        Assert.False(code.ForSales);
    }

    // ZPDV Article 61 (2): 50% of the input tax on passenger cars cannot be deducted. By hand: 1,000 net x 25% = 250, claim 125.
    [Fact]
    public void PassengerCar_HalfClaimable()
    {
        TaxCodeRule code = PurchaseCode("vehicles");

        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal(0.5m, part.ClaimableShare);
        Assert.Equal(250.00m, Tax(code.Id, 1000.00m, SaleDate));
        Assert.Equal(125.00m, Tax(code.Id, 1000.00m, SaleDate) * part.ClaimableShare!.Value);
        Assert.False(code.ForSales);
    }

    // ZPDV Article 58 (1): ordinary purchases keep the whole input tax.
    [Fact]
    public void OrdinaryPurchase_FullyClaimable()
    {
        Assert.Equal(1m, Rules.Part("hr-vat-25")!.ClaimableShare);
        Assert.True(Rules.Code("standard")!.ForPurchases);
    }

    // ZPDV Article 75 (1) 6: a registered recipient owes the tax on services from a supplier abroad, and deducts it (Article 58 (2)). By hand: 1,000 x 25% = 250.
    [Fact]
    public void ServicesFromAbroad_ReverseCharge()
    {
        TaxCodeRule code = Rules.Code("reverse-charge-purchase")!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(250.00m, Tax("reverse-charge-purchase", 1000.00m, SaleDate));
        Assert.Equal("reverse-charge-purchase", Rules.PlaceOfSupply.ImportedServicesCode);
        Assert.Null(code.Parts.Single().ClaimableShare);
        Assert.Equal(1m, Rules.Part(code.Parts.Single().PartId)!.ClaimableShare);
    }

    // ZPDV Article 79 (7): the invoice says "prijenos porezne obveze" or "reverse charge".
    [Fact]
    public void ReverseChargeSale_NoteOnTheInvoice()
    {
        TaxCodeRule code = Rules.Code("reverse-charge-sale")!;

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.False(code.ForPurchases);
        Assert.Contains("Prijenos porezne obveze", code.InvoiceNote);
        Assert.Contains("reverse charge", code.InvoiceNote);
        Assert.Equal("reverse-charge-sale", Rules.PlaceOfSupply.BusinessServicesAbroadCode);
    }

    // ZPDV Article 75 (3) a, b, g: construction services, waste and rebar between registered taxpayers are a domestic reverse charge, so the purchase code is not only for foreign suppliers.
    [Fact]
    public void ReverseChargeNameCoversDomesticSectors()
    {
        string name = Rules.Code("reverse-charge-purchase")!.Name;

        Assert.Contains("construction", name);
        Assert.Contains("waste", name);
    }

    // ZPDV Article 45 (1) 1: goods sent out of the EU are exempt, and Article 58 (6) keeps the input tax.
    [Fact]
    public void Export_ZeroRated()
    {
        TaxCodeRule code = Rules.Code("zero")!;

        Assert.Equal("zero", Rules.PlaceOfSupply.ExportCode);
        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.Equal(0m, Tax("zero", 100.00m, SaleDate));
        Assert.Contains("članku 45.", code.InvoiceNote);
    }

    // ZPDV Article 41 (1) a: goods sent to a VAT registered buyer in another member state are exempt, and Article 58 (6) keeps the input tax.
    [Fact]
    public void IntraEuSupply_ZeroRated()
    {
        TaxCodeRule code = Rules.Code("eu-supply")!;

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.False(code.ForPurchases);
        Assert.Contains("članku 41.", code.InvoiceNote);
    }

    // ZPDV Article 85 (6) as changed by NN 151/25 Article 4 (from 2026-01-01): the return is due on the last day of the month after the period.
    [Theory]
    [InlineData(2027, 1, 31, 2027, 2, 28)]
    [InlineData(2027, 2, 28, 2027, 3, 31)]
    [InlineData(2027, 6, 30, 2027, 7, 31)]
    [InlineData(2027, 12, 31, 2028, 1, 31)]
    public void DueDates_Monthly(int py, int pm, int pd, int dy, int dm, int dd)
    {
        Assert.Equal(new DateTime(dy, dm, dd), Due(SalesTaxFrequency.Monthly, new DateTime(py, pm, pd)));
    }

    // ZPDV Article 85 (6) with Article 84 (2): a quarterly return is due the last day of the month after the quarter.
    [Theory]
    [InlineData(2027, 3, 31, 2027, 4, 30)]
    [InlineData(2027, 6, 30, 2027, 7, 31)]
    [InlineData(2027, 9, 30, 2027, 10, 31)]
    [InlineData(2027, 12, 31, 2028, 1, 31)]
    public void DueDates_Quarterly(int py, int pm, int pd, int dy, int dm, int dd)
    {
        Assert.Equal(new DateTime(dy, dm, dd), Due(SalesTaxFrequency.Quarterly, new DateTime(py, pm, pd)));
    }

    // ZPDV Article 84 (1) and (2): a month, or a quarter when last year's sales including VAT were under EUR 110,000. There is no annual VAT return.
    [Fact]
    public void Frequencies()
    {
        TaxAgencyRule agency = Rules.Agency("hr-pu")!;

        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Monthly, agency.DefaultFrequency);
        Assert.Equal("EUR", agency.Currency);
        Assert.Null(agency.Region);
    }

    [Fact]
    public void AllPartsOwedToPorezneUprave()
    {
        Assert.Single(Rules.Agencies);
        Assert.All(Rules.Parts, p => Assert.Equal("hr-pu", p.AgencyId));
    }

    // ZPDV Articles 125.i and 125.k: cash basis up to EUR 2,000,000 of sales in the previous year, and there is no flat scheme for the return.
    [Fact]
    public void CashBasisAllowed_NoSimplifiedScheme()
    {
        FilingMethodRule regular = Assert.Single(Rules.FilingMethods);

        Assert.Equal("regular", regular.Id);
        Assert.Equal(FilingMethodKind.Regular, regular.Kind);
        Assert.True(regular.IsDefault);
        Assert.True(regular.CashBasisAllowed);
    }

    // ZPDV Article 90 (1) and Porezna uprava (freelancers page): EUR 60,000 of annual sales in the previous or the current calendar year.
    [Fact]
    public void SmallTaxpayerThreshold_60000()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal(60000m, threshold.Amount);
        Assert.Equal("EUR", threshold.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
        Assert.Equal("hr-pu", threshold.AgencyId);
        Assert.Contains("60,000", threshold.Text);
    }

    // ZPDV Article 13 (1), Article 17 (1): goods at the place they are sent from or, at a distance, to the customer; services to a business at the customer's seat.
    [Fact]
    public void PlaceOfSupply()
    {
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;

        Assert.Equal(PlaceOfSupplyRule.Customer, place.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, place.Services);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code(place.ExportCode)!.Treatment);
    }

    // ZPDV Article 26 and Article 75 (1) 6, (2): a seller abroad owes Croatian tax on goods and e-services to consumers, and the business customer owes it on other services.
    [Fact]
    public void ForeignSellers()
    {
        ForeignSellerRule rule = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.Owed, rule.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, rule.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, rule.ServicesToBusinesses);
    }

    // Zakon o zastiti potrosaca Article 4 point 14: the retail price includes taxes.
    [Fact]
    public void PricesIncludeTax_EuMember()
    {
        Assert.True(Rules.PricesIncludeTax);
        Assert.Equal("EU", Rules.MemberOf);
        Assert.Equal("EUR", Rules.Currency);
    }

    [Fact]
    public void NoTaxCode_OutOfScope()
    {
        TaxCodeRule none = Rules.Code("none")!;

        Assert.Equal(TaxTreatment.OutOfScope, none.Treatment);
        Assert.Empty(none.Parts);
    }

    // The 5% on gas and heating ends on 2027-03-31, the next announced change.
    [Fact]
    public void FileDates_AndSources()
    {
        Assert.Equal(new DateTime(2026, 12, 25), Rules.CheckedOn);
        Assert.Equal(new DateTime(2027, 3, 31), Rules.ReviewBy);
        Assert.Contains(Rules.Sources, s => s.Url.Contains("zakon.hr/z/1455"));
        Assert.Contains(Rules.Sources, s => s.Url.StartsWith("https://narodne-novine.nn.hr/"));
        Assert.Contains(Rules.Sources, s => s.Url.StartsWith("https://porezna-uprava.gov.hr/"));
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
