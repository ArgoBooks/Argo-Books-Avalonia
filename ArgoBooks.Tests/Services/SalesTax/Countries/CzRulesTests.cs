using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class CzRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("CZ");

    private static decimal Tax(string codeId, decimal amount, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"CZ has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static decimal Claimable(string codeId, string partId)
    {
        TaxCodeRule code = Rules.Code(codeId)!;
        return code.Parts.Single(p => p.PartId == partId).ClaimableShare ?? Rules.Part(partId)!.ClaimableShare;
    }

    private static DateTime? Due(SalesTaxFrequency frequency, DateTime periodEnd) =>
        SalesTaxDueDates.For(Rules, "cz-fs", periodEnd, frequency);

    [Fact(DisplayName = "Standard sale 100.00 owes 21.00 (VAT Act section 47(1) a)")]
    public void StandardSale() => Assert.Equal(21.00m, Tax("standard", 100.00m, SaleDate));

    [Fact(DisplayName = "Standard sale 19.99 owes 4.20 (21% of 19.99 is 4.1979, section 47(1) a)")]
    public void StandardSale_Rounds() => Assert.Equal(4.20m, Tax("standard", 19.99m, SaleDate));

    [Fact(DisplayName = "Reduced sale 19.99 owes 2.40 (12% of 19.99 is 2.3988, section 47(1) b)")]
    public void ReducedSale_Rounds() => Assert.Equal(2.40m, Tax("reduced", 19.99m, SaleDate));

    [Theory(DisplayName = "Reduced code per product kind, Annexes 2 and 3 of the VAT Act")]
    [InlineData("reduced-food", "groceries")]
    [InlineData("reduced-restaurant", "restaurantMeals")]
    [InlineData("reduced-medicine", "medicine")]
    [InlineData("reduced-medical-devices", "medicalDevices")]
    [InlineData("reduced-passenger-transport", "passengerTransport")]
    [InlineData("reduced-accommodation", "accommodation")]
    [InlineData("reduced-newspapers", "newspapers")]
    public void ReducedKinds(string codeId, string kind)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal(kind, code.ProductKind);
        Assert.Equal(12.00m, Tax(codeId, 100.00m, SaleDate));
    }

    [Fact(DisplayName = "Standard code is the default sale and purchase code and is not reduced")]
    public void StandardIsDefault()
    {
        TaxCodeRule code = Rules.Code("standard")!;

        Assert.True(code.IsDefault);
        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.Equal("cz-vat", Assert.Single(code.Parts).PartId);
    }

    [Fact(DisplayName = "Books are exempt with the right to deduct, section 71i")]
    public void Books()
    {
        TaxCodeRule code = Rules.Code("books")!;

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.Equal("books", code.ProductKind);
        Assert.Empty(code.Parts);
        Assert.Equal(0m, Tax("books", 100.00m, SaleDate));
    }

    [Theory(DisplayName = "Exempt without the right to deduct, section 51(1)")]
    [InlineData("exempt-financial", "financialServices")]
    [InlineData("exempt-insurance", "insurance")]
    [InlineData("exempt-education", "education")]
    [InlineData("exempt-healthcare", "healthcare")]
    [InlineData("exempt-rent", "residentialRent")]
    [InlineData("exempt-land", "land")]
    public void ExemptKinds(string codeId, string kind)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Equal(kind, code.ProductKind);
        Assert.Empty(code.Parts);
    }

    [Theory(DisplayName = "Representation is not claimable, VAT Act section 72(6) with Income Tax Act section 25(1) t)")]
    [InlineData("meals-reduced", "meals", "cz-vat-reduced")]
    [InlineData("entertainment", "entertainment", "cz-vat")]
    [InlineData("gifts", "gifts", "cz-vat")]
    public void RepresentationNotClaimable(string codeId, string kind, string partId)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal(kind, code.PurchaseKind);
        Assert.Equal(0m, Claimable(codeId, partId));
    }

    [Fact(DisplayName = "A standard purchase is fully claimable, section 72(1)")]
    public void StandardPurchaseFullyClaimable() => Assert.Equal(1m, Claimable("standard", "cz-vat"));

    [Fact(DisplayName = "Purchase of services from abroad: the buyer declares 21%, section 108(3) a) 1.")]
    public void ReverseChargePurchase()
    {
        TaxCodeRule code = Rules.Code("reverse-charge-purchase")!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(21.00m, Tax("reverse-charge-purchase", 100.00m, SaleDate));
        Assert.Equal("reverse-charge-purchase", Rules.PlaceOfSupply.ImportedServicesCode);
    }

    [Fact(DisplayName = "Sale side of the reverse charge says the customer pays the tax, section 29(2) c)")]
    public void ReverseChargeSale()
    {
        TaxCodeRule code = Rules.Code("reverse-charge-sale")!;

        Assert.False(code.ForPurchases);
        Assert.Equal("daň odvede zákazník", code.InvoiceNote);
        Assert.Equal(0m, Tax("reverse-charge-sale", 100.00m, SaleDate));
        Assert.Equal("reverse-charge-sale", Rules.PlaceOfSupply.BusinessServicesAbroadCode);
    }

    [Fact(DisplayName = "Export and EU supplies are exempt with the right to deduct, section 63(1)")]
    public void Export()
    {
        TaxCodeRule code = Rules.Code("export")!;

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);
        Assert.Equal(0m, Tax("export", 100.00m, SaleDate));
    }

    [Fact(DisplayName = "Place of supply: goods follow the customer, services to consumers the seller, sections 7, 8 and 9(2)")]
    public void PlaceOfSupply()
    {
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, Rules.PlaceOfSupply.Services);
        Assert.Contains(Rules.PlaceOfSupply.Exceptions, e => e.ProductKind == "accommodation" && e.Place == PlaceOfSupplyRule.Business);
    }

    [Fact(DisplayName = "Foreign sellers: goods taxed, digital services to consumers taxed, business services reverse charged, sections 8, 10i, 108(3)")]
    public void ForeignSellers()
    {
        ForeignSellerRule sellers = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.Owed, sellers.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, sellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, sellers.ServicesToBusinesses);
    }

    [Fact(DisplayName = "Rate change: the reduced rate is 12% from 2024-01-01 and none before, 349/2023 Sb. Cl. LX point 5")]
    public void ReducedRateChange()
    {
        TaxPartRule reduced = Rules.Part("cz-vat-reduced")!;

        Assert.Null(reduced.PercentOn(new DateTime(2023, 12, 31)));
        Assert.Equal(12m, reduced.PercentOn(new DateTime(2024, 1, 1)));
        Assert.Equal(21m, Rules.Part("cz-vat")!.PercentOn(new DateTime(2024, 1, 1)));
    }

    [Fact(DisplayName = "No simplified scheme: one regular method and no cash basis, VAT Act has none")]
    public void NoSchemes()
    {
        FilingMethodRule method = Assert.Single(Rules.FilingMethods);

        Assert.Equal("regular", method.Id);
        Assert.Equal(FilingMethodKind.Regular, method.Kind);
        Assert.False(method.CashBasisAllowed);
    }

    [Fact(DisplayName = "Monthly is the tax period, quarterly is allowed, sections 99 and 99a")]
    public void Frequencies()
    {
        TaxAgencyRule agency = Rules.Agency("cz-fs")!;

        Assert.Equal(SalesTaxFrequency.Monthly, agency.DefaultFrequency);
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly], agency.Frequencies);
    }

    [Theory(DisplayName = "Monthly return due the 25th day after the month, Tax Procedure Code section 136(4)")]
    [InlineData("2027-01-31", "2027-02-25")]
    [InlineData("2027-04-30", "2027-05-25")]
    [InlineData("2027-09-30", "2027-10-25")]
    public void MonthlyDue(string periodEnd, string due) =>
        Assert.Equal(DateTime.Parse(due), Due(SalesTaxFrequency.Monthly, DateTime.Parse(periodEnd)));

    [Theory(DisplayName = "Quarterly return due the 25th day after the quarter, Tax Procedure Code section 136(4)")]
    [InlineData("2027-09-30", "2027-10-25")]
    [InlineData("2027-12-31", "2028-01-25")]
    public void QuarterlyDue(string periodEnd, string due) =>
        Assert.Equal(DateTime.Parse(due), Due(SalesTaxFrequency.Quarterly, DateTime.Parse(periodEnd)));

    [Fact(DisplayName = "Thresholds: residents CZK 2,000,000 in the calendar year (section 6(1)), outside sellers from the first sale (section 6c)")]
    public void Thresholds()
    {
        ThresholdRule outside = Rules.Thresholds.Single(t => t.Amount == 0m);
        ThresholdRule resident = Rules.Thresholds.Single(t => t.Amount == 2000000m);

        Assert.Equal(2000000m, Rules.Thresholds.First().Amount);
        Assert.Equal(0m, outside.Amount);
        Assert.Equal("CZK", resident.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, resident.Basis);
        Assert.Equal("cz-fs", resident.AgencyId);
    }

    [Fact(DisplayName = "A resident also becomes a payer the day after current-year sales pass CZK 2,536,500 (section 6(2)(b))")]
    public void CurrentYearThreshold()
    {
        ThresholdRule current = Rules.Thresholds.Single(t => t.Amount == 2536500m);

        Assert.Equal("CZK", current.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, current.Basis);
        Assert.Contains("day after", current.Text);
    }

    [Fact(DisplayName = "Consumer prices include VAT, Prices Act section 13(3)")]
    public void PricesIncludeTax()
    {
        Assert.True(Rules.PricesIncludeTax);
        Assert.Equal("EU", Rules.MemberOf);
        Assert.Equal("CZK", Rules.Currency);
    }

    [Fact]
    public void ValidatorPasses() => Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
}
