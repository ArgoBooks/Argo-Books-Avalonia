using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class PhRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("PH");

    private static decimal Tax(string codeId, decimal amount, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"PH has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd) =>
        SalesTaxDueDates.For(Rules, "ph-bir", periodEnd, frequency)!.Value;

    [Fact(DisplayName = "Standard sale is 12% VAT (RA 11976 s.106(A), RA 10963 s.106(A))")]
    public void StandardSale()
    {
        Assert.Equal(12.00m, Tax("vat", 100.00m, new DateTime(2027, 2, 15)));
        // 1,234.56 x 12% = 148.1472 by hand.
        Assert.Equal(148.15m, Tax("vat", 1234.56m, new DateTime(2027, 2, 15)));
    }

    [Fact(DisplayName = "VAT is owed to the Bureau of Internal Revenue")]
    public void VatAgency()
    {
        TaxPartRule part = Rules.Part("ph-vat")!;

        Assert.Equal("ph-bir", part.AgencyId);
        Assert.Equal("PHP", Rules.Currency);
    }

    [Fact(DisplayName = "VAT rate is 12% on 2006-01-01 and unset the day before (RA 9337 s.106, restated by RA 10963 and RA 11976)")]
    public void RateDates()
    {
        TaxPartRule part = Rules.Part("ph-vat")!;

        Assert.Null(part.PercentOn(new DateTime(2005, 12, 31)));
        Assert.Equal(12m, part.PercentOn(new DateTime(2006, 1, 1)));
        Assert.Equal(12m, part.PercentOn(new DateTime(2018, 1, 1)));
        Assert.Equal(12m, part.PercentOn(new DateTime(2027, 6, 30)));
    }

    [Theory(DisplayName = "Zero-rated, exempt and export codes charge nothing (RA 9337 s.108(B), RA 12023 s.109)")]
    [InlineData("zero", TaxTreatment.ZeroRated)]
    [InlineData("export", TaxTreatment.ZeroRated)]
    [InlineData("services-abroad", TaxTreatment.ZeroRated)]
    [InlineData("exempt", TaxTreatment.Exempt)]
    public void UntaxedCodes(string id, TaxTreatment treatment)
    {
        TaxCodeRule code = Rules.Code(id)!;

        Assert.Equal(treatment, code.Treatment);
        Assert.Empty(code.Parts);
        Assert.Equal(0m, Tax(id, 100m, new DateTime(2027, 2, 15)));
    }

    [Fact(DisplayName = "Education is exempt (RA 12023 s.109(H))")]
    public void EducationExempt()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == "education");

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
    }

    [Fact(DisplayName = "Digital services bought from a non-resident are reverse charged at 12% (RA 12023 s.114(D))")]
    public void ReverseChargePurchase()
    {
        TaxCodeRule code = Rules.Code(Rules.PlaceOfSupply.ImportedServicesCode!)!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal("ph-vat", Assert.Single(code.Parts).PartId);
        Assert.Equal(12.00m, Tax(code.Id, 100m, new DateTime(2027, 2, 15)));
    }

    [Fact(DisplayName = "Foreign sellers: digital services to consumers owe VAT, to businesses are reverse charged, goods are taxed at import (RA 12023 s.108-B; RA 10963 s.107)")]
    public void ForeignSellers()
    {
        ForeignSellerRule sellers = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.DigitalOnly, sellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, sellers.ServicesToBusinesses);
        Assert.Equal(ForeignSellerRule.NotOwed, sellers.GoodsToConsumers);
    }

    [Fact(DisplayName = "Place of supply: goods and services by customer, exports and services abroad zero-rated (RA 9337 s.108(B))")]
    public void PlaceOfSupply()
    {
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;

        Assert.Equal(PlaceOfSupplyRule.Customer, place.Goods);
        Assert.Equal(PlaceOfSupplyRule.Customer, place.Services);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code(place.ExportCode)!.Treatment);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code(place.BusinessServicesAbroadCode!)!.Treatment);
    }

    [Fact(DisplayName = "Percentage tax for non-VAT sellers is 3% of gross sales (RA 11976 s.116), and 1% from 2020-07-01 to 2023-06-30 (RA 11534 s.13)")]
    public void PercentageTax()
    {
        FilingMethodRule method = Rules.FilingMethods.Single(m => m.Kind == FilingMethodKind.PercentOfSales);
        Assert.Equal(2, method.Rates.Count);
        Assert.Equal(1m, method.Rates[0].Percent);
        Assert.Equal(new DateTime(2020, 7, 1), method.Rates[0].From);
        SchemeRateRule rate = method.Rates[1];

        Assert.Equal(3m, rate.Percent);
        Assert.Equal(new DateTime(2023, 7, 1), rate.From);
        Assert.Equal(FilingMethodRule.TaxExcluded, method.Base);
        // 10,000 x 3% = 300 and 2,500.50 x 3% = 75.015 which rounds to 75.02, by hand.
        Assert.Equal(300.00m, Math.Round(10000m * rate.Percent / 100m, 2, MidpointRounding.AwayFromZero));
        Assert.Equal(75.02m, Math.Round(2500.50m * rate.Percent / 100m, 2, MidpointRounding.AwayFromZero));
    }

    [Fact(DisplayName = "The regular method is the default and has no cash basis (RA 11976 s.114 returns on invoiced sales)")]
    public void RegularMethod()
    {
        FilingMethodRule regular = Rules.FilingMethods.Single(m => m.IsDefault);

        Assert.Equal(FilingMethodKind.Regular, regular.Kind);
        Assert.False(regular.CashBasisAllowed);
    }

    [Fact(DisplayName = "Returns are quarterly only (RA 11976 s.114(A), s.128)")]
    public void QuarterlyOnly()
    {
        TaxAgencyRule agency = Rules.Agency("ph-bir")!;

        Assert.Equal([SalesTaxFrequency.Quarterly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Quarterly, agency.DefaultFrequency);
    }

    [Theory(DisplayName = "Quarterly return is due 25 days after the quarter ends (RA 11976 s.114(A), 2027 dates)")]
    [InlineData(2027, 3, 31, 2027, 4, 25)]
    [InlineData(2027, 6, 30, 2027, 7, 25)]
    [InlineData(2027, 9, 30, 2027, 10, 25)]
    [InlineData(2027, 12, 31, 2028, 1, 25)]
    public void QuarterlyDueDates(int y, int m, int d, int dy, int dm, int dd)
    {
        Assert.Equal(new DateTime(dy, dm, dd), Due(SalesTaxFrequency.Quarterly, new DateTime(y, m, d)));
    }

    [Fact(DisplayName = "VAT registration threshold is PHP 3,000,000 (RA 11976 s.109(CC), s.236(F))")]
    public void Threshold()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal("ph-bir", threshold.AgencyId);
        Assert.Equal(3_000_000m, threshold.Amount);
        Assert.Equal("PHP", threshold.Currency);
        Assert.Equal(ThresholdRule.Previous12Months, threshold.Basis);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
