using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class NzRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("NZ");

    private static decimal Gst(decimal amountBeforeTax, DateTime date) =>
        Math.Round(amountBeforeTax * Rules.Part("nz-gst")!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero);

    private static DateTime? Due(SalesTaxFrequency frequency, DateTime periodEnd) =>
        SalesTaxDueDates.For(Rules, "nz-ird", periodEnd, frequency);

    [Fact(DisplayName = "IR375 March 2026 p.6: adding GST, $100 x 15% = $15")]
    public void StandardSale()
    {
        TaxCodeRule code = Rules.Code("gst")!;

        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.Equal("nz-gst", Assert.Single(code.Parts).PartId);
        Assert.Equal("nz-ird", Rules.Part("nz-gst")!.AgencyId);
        Assert.Equal(15.00m, Gst(100.00m, SaleDate));
        Assert.True(code.IsDefault);
    }

    [Fact(DisplayName = "IRD GST rate increase page: a $2,000 fridge including GST holds $260.87 of GST at 3/23")]
    public void TaxFractionIsThreeOver23()
    {
        decimal rate = Rules.Part("nz-gst")!.PercentOn(SaleDate)!.Value;
        decimal included = Math.Round(2000m * rate / (100m + rate), 2, MidpointRounding.AwayFromZero);

        Assert.Equal(260.87m, included);
    }

    [Fact(DisplayName = "IRD GST rate increase page: 15% applies from 1 October 2010")]
    public void RateStartsOnItsDate()
    {
        TaxPartRule part = Rules.Part("nz-gst")!;

        Assert.Null(part.PercentOn(new DateTime(2010, 9, 30)));
        Assert.Equal(15m, part.PercentOn(new DateTime(2010, 10, 1)));
        Assert.Equal(15m, part.PercentOn(new DateTime(2027, 12, 31)));
    }

    [Fact(DisplayName = "IR375 p.8 and p.38: exported goods and services to overseas buyers are zero-rated")]
    public void ZeroRatedAndExport()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("export")!.Treatment);
        Assert.Empty(Rules.Code("zero")!.Parts);
    }

    [Theory(DisplayName = "IR375 p.8 and p.38: financial services and residential rent are exempt")]
    [InlineData("financial-services", "financialServices")]
    [InlineData("residential-rent", "residentialRent")]
    public void ExemptCodes(string codeId, string productKind)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Equal(productKind, code.ProductKind);
        Assert.Empty(code.Parts);
    }

    [Fact(DisplayName = "IR375 p.34: a $230 client lunch has $30 GST and $15.00 of it is not claimable")]
    public void Entertainment_HalfClaimable()
    {
        TaxCodeRule code = Rules.Code("entertainment-gst")!;
        CodePartRule part = Assert.Single(code.Parts);
        decimal tax = Gst(200.00m, SaleDate);
        decimal claimable = Math.Round(tax * part.ClaimableShare!.Value, 2, MidpointRounding.AwayFromZero);

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal("entertainment", code.PurchaseKind);
        Assert.Equal(30.00m, tax);
        Assert.Equal(0.5m, part.ClaimableShare);
        Assert.Equal(15.00m, claimable);
        Assert.Equal(15.00m, tax - claimable);
    }

    [Fact(DisplayName = "Special supplies page: imported services owe GST under the reverse charge")]
    public void ImportedServices_ReverseCharge()
    {
        TaxCodeRule code = Rules.Code(Rules.PlaceOfSupply.ImportedServicesCode!)!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.Equal("nz-gst", Assert.Single(code.Parts).PartId);
        Assert.False(code.ForSales);
        Assert.Equal(15.00m, Gst(100.00m, SaleDate));
    }

    [Fact(DisplayName = "IR375 p.38 and remote services page: sales abroad are zero-rated, overseas sellers owe GST")]
    public void PlaceOfSupply()
    {
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;

        Assert.Equal(PlaceOfSupplyRule.Customer, place.Goods);
        Assert.Equal(PlaceOfSupplyRule.Customer, place.Services);
        Assert.Equal("export", place.ExportCode);
        Assert.Null(place.BusinessServicesAbroadCode);
        Assert.Equal(ForeignSellerRule.Owed, Rules.ForeignSellers!.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.Owed, Rules.ForeignSellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, Rules.ForeignSellers.ServicesToBusinesses);
    }

    [Fact(DisplayName = "IR375 p.5: register above NZ$60,000 in 12 months")]
    public void Threshold()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal(60000m, threshold.Amount);
        Assert.Equal("NZD", threshold.Currency);
        Assert.Equal(ThresholdRule.Previous12Months, threshold.Basis);
        Assert.Equal("nz-ird", threshold.AgencyId);
    }

    [Fact(DisplayName = "IR375 p.7: monthly, 2-monthly (the default) and 6-monthly returns")]
    public void Frequencies()
    {
        TaxAgencyRule agency = Rules.Agency("nz-ird")!;

        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.TwoMonthly, SalesTaxFrequency.HalfYearly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.TwoMonthly, agency.DefaultFrequency);
    }

    [Fact(DisplayName = "IR375 p.7: due on the 28th of the month after the period ends")]
    public void DueDates_TwentyEighth()
    {
        Assert.Equal(new DateTime(2027, 6, 28), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 5, 31)));
        Assert.Equal(new DateTime(2027, 9, 28), Due(SalesTaxFrequency.TwoMonthly, new DateTime(2027, 8, 31)));
        Assert.Equal(new DateTime(2027, 10, 28), Due(SalesTaxFrequency.HalfYearly, new DateTime(2027, 9, 30)));
    }

    [Fact(DisplayName = "IR375 p.7: a period ending 31 March is due 7 May")]
    public void DueDates_MarchPeriodDueMay7()
    {
        Assert.Equal(new DateTime(2027, 5, 7), Due(SalesTaxFrequency.TwoMonthly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 5, 7), Due(SalesTaxFrequency.HalfYearly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 5, 7), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 3, 31)));
    }

    [Fact(DisplayName = "IR375 p.7: a period ending 30 November is due 15 January")]
    public void DueDates_NovemberPeriodDueJanuary15()
    {
        Assert.Equal(new DateTime(2027, 1, 15), Due(SalesTaxFrequency.TwoMonthly, new DateTime(2026, 11, 30)));
        Assert.Equal(new DateTime(2027, 1, 15), Due(SalesTaxFrequency.Monthly, new DateTime(2026, 11, 30)));
    }

    [Fact(DisplayName = "IR375 p.7: payments basis is allowed up to NZ$2 million, and there is no simplified scheme")]
    public void FilingMethods()
    {
        FilingMethodRule method = Assert.Single(Rules.FilingMethods);

        Assert.Equal(FilingMethodKind.Regular, method.Kind);
        Assert.True(method.IsDefault);
        Assert.True(method.CashBasisAllowed);
        Assert.Equal(["regular"], Rules.Agency("nz-ird")!.FilingMethods);
    }

    [Fact(DisplayName = "Commerce Commission pricing fact sheet: consumer prices include GST")]
    public void PricesIncludeTax()
    {
        Assert.True(Rules.PricesIncludeTax);
        Assert.Equal("NZD", Rules.Currency);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
