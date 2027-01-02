using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class BwRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("BW");

    private static decimal Tax(string codeId, decimal amount, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"BW has no code {codeId}.");
        return code.Parts.Sum(p =>
            Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static decimal ClaimableShare(string codeId)
    {
        CodePartRule part = Assert.Single(Rules.Code(codeId)!.Parts);
        return part.ClaimableShare ?? Rules.Part(part.PartId)!.ClaimableShare;
    }

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("bw-burs")!.Due.Single(d => d.Frequency == frequency);
        Assert.Equal(DueRule.DaysAfterEnd, rule.Rule);
        return periodEnd.AddDays(rule.Days!.Value);
    }

    [Fact]
    public void StandardSale_14Percent_VatAct2026Section7()
    {
        Assert.Equal(14.00m, Tax("standard", 100.00m, new DateTime(2027, 2, 15)));
        Assert.Equal(35.00m, Tax("standard", 250.00m, new DateTime(2027, 2, 15)));
        Assert.Equal(14.00m, Tax("standard", 99.99m, new DateTime(2027, 2, 15)));
    }

    [Fact]
    public void StandardRate_StartedOn2021April1_NewsletterAug2021Page22()
    {
        TaxPartRule vat = Rules.Part("bw-vat")!;

        Assert.Equal(14m, vat.PercentOn(new DateTime(2021, 4, 1)));
        Assert.Equal(14m, vat.PercentOn(new DateTime(2026, 6, 30)));
        Assert.Equal(14m, vat.PercentOn(new DateTime(2026, 7, 1)));
        Assert.Null(vat.PercentOn(new DateTime(2021, 3, 31)));
        Assert.Single(vat.Rates);
    }

    [Fact]
    public void StandardCode_IsTheDefaultSalesCode()
    {
        TaxCodeRule standard = Rules.Code("standard")!;

        Assert.Equal(TaxTreatment.Standard, standard.Treatment);
        Assert.True(standard.IsDefault);
        Assert.Equal("bw-burs", Rules.Part(Assert.Single(standard.Parts).PartId)!.AgencyId);
    }

    [Fact]
    public void PricesAreShownWithVat_VatAct2026Section17()
    {
        Assert.True(Rules.PricesIncludeTax);
        Assert.Equal("BWP", Rules.Currency);
    }

    [Theory]
    [InlineData("zero", TaxTreatment.ZeroRated)]
    [InlineData("export", TaxTreatment.ZeroRated)]
    [InlineData("exempt-financial", TaxTreatment.Exempt)]
    [InlineData("exempt-education", TaxTreatment.Exempt)]
    [InlineData("exempt-public-transport", TaxTreatment.Exempt)]
    [InlineData("exempt-residential-rent", TaxTreatment.Exempt)]
    public void ZeroAndExemptCodes_CarryNoTax(string codeId, TaxTreatment treatment)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(treatment, code.Treatment);
        Assert.Equal(0m, Tax(codeId, 1000.00m, new DateTime(2027, 2, 15)));
    }

    [Theory]
    [InlineData("exempt-financial", "financialServices")]
    [InlineData("exempt-education", "education")]
    [InlineData("exempt-public-transport", "passengerTransport")]
    [InlineData("exempt-residential-rent", "residentialRent")]
    public void ExemptSchedule2_MappedToProductKinds(string codeId, string kind)
    {
        Assert.Equal(kind, Rules.Code(codeId)!.ProductKind);
    }

    [Fact]
    public void ExportCode_IsForSalesOnly()
    {
        Assert.False(Rules.Code("export")!.ForPurchases);
    }

    [Theory]
    [InlineData("vehicles-no-credit", "vehicles")]
    [InlineData("entertainment-no-credit", "entertainment")]
    [InlineData("meals-no-credit", "meals")]
    public void DeniedPurchases_PassengerVehicleAndEntertainment_VatAct2026Section32(string codeId, string kind)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal(kind, code.PurchaseKind);
        Assert.Equal(0m, ClaimableShare(codeId));
        Assert.Equal(14.00m, Tax(codeId, 100.00m, new DateTime(2027, 2, 15)));
    }

    [Fact]
    public void ImportedServices_ReverseChargedAt14Percent_VatAct2026Sections7And28()
    {
        TaxCodeRule purchase = Rules.Code("reverse-charge-purchase")!;

        Assert.Equal(TaxTreatment.ReverseCharge, purchase.Treatment);
        Assert.False(purchase.ForSales);
        Assert.Equal(140.00m, Tax("reverse-charge-purchase", 1000.00m, new DateTime(2027, 2, 15)));
        Assert.Equal("reverse-charge-purchase", Rules.PlaceOfSupply.ImportedServicesCode);
        Assert.Equal(ForeignSellerRule.ReverseCharge, Rules.ForeignSellers!.ServicesToBusinesses);
    }

    [Fact]
    public void PlaceOfSupply_HomeExportAndCustomersAbroad_VatAct2026Schedule1()
    {
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;

        Assert.Equal("customer", place.Goods);
        Assert.Equal("customer", place.Services);
        Assert.Equal("export", place.ExportCode);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code(place.ExportCode)!.Treatment);
        Assert.Null(place.BusinessServicesAbroadCode);
    }

    [Fact]
    public void ForeignSellers_RemoteServicesToConsumersOwed()
    {
        Assert.Equal(ForeignSellerRule.DigitalOnly, Rules.ForeignSellers!.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.NotOwed, Rules.ForeignSellers.GoodsToConsumers);
    }

    [Fact]
    public void Frequencies_TwoMonthlyAndMonthly_VatAct2026Section54()
    {
        TaxAgencyRule agency = Rules.Agency("bw-burs")!;

        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.TwoMonthly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.TwoMonthly, agency.DefaultFrequency);
    }

    [Fact]
    public void DueDates_28DaysAfterPeriodEnd_VatAct2026Section65()
    {
        Assert.Equal(new DateTime(2027, 2, 28), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 4, 28), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 3, 28), Due(SalesTaxFrequency.TwoMonthly, new DateTime(2027, 2, 28)));
        Assert.Equal(new DateTime(2028, 1, 28), Due(SalesTaxFrequency.TwoMonthly, new DateTime(2027, 12, 31)));
    }

    [Fact]
    public void FilingMethod_RegularOnly_NoCashBasis_VatAct2026Section23()
    {
        FilingMethodRule method = Assert.Single(Rules.FilingMethods);

        Assert.Equal(FilingMethodKind.Regular, method.Kind);
        Assert.True(method.IsDefault);
        Assert.False(method.CashBasisAllowed);
    }

    [Fact]
    public void Thresholds_Schedule5Paragraphs2And3()
    {
        ThresholdRule resident = Rules.Thresholds.Single(t => t.Amount == 1_000_000m);
        ThresholdRule remote = Rules.Thresholds.Single(t => t.Amount == 500_000m);

        Assert.Equal("bw-burs", resident.AgencyId);
        Assert.Equal("BWP", resident.Currency);
        Assert.Equal("bw-burs", remote.AgencyId);
        Assert.Equal(2, Rules.Thresholds.Count);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
