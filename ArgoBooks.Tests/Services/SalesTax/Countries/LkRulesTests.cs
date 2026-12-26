using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class LkRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("LK");

    private static decimal Tax(string partId, decimal amount, DateTime date)
    {
        TaxPartRule part = Rules.Part(partId)!;
        return Math.Round(amount * part.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero);
    }

    private static DateTime? Due(SalesTaxFrequency frequency, DateTime periodEnd) => SalesTaxDueDates.For(Rules, "lk-ird", periodEnd, frequency);

    // Act s2(3)(ix) PDF p.11: 18% for taxable periods from 1 January 2024.
    [Fact]
    public void StandardSale_18Percent_OfOneThousand()
    {
        Assert.Equal(180.00m, Tax("lk-vat", 1000.00m, new DateTime(2027, 2, 15)));
    }

    // Hand case: 1,234.57 x 18% = 222.2226, rounds to 222.22.
    [Fact]
    public void StandardSale_RoundsToTheCent()
    {
        Assert.Equal(222.22m, Tax("lk-vat", 1234.57m, new DateTime(2027, 2, 15)));
    }

    // Act s2(3) PDF p.11: 15% to 31 Dec 2023, 18% from 1 Jan 2024.
    [Fact]
    public void RateChange_DayBeforeIsFifteen_DayOfIsEighteen()
    {
        TaxPartRule part = Rules.Part("lk-vat")!;

        Assert.Equal(15m, part.PercentOn(new DateTime(2023, 12, 31)));
        Assert.Equal(18m, part.PercentOn(new DateTime(2024, 1, 1)));
    }

    // Act s2(3)(viii) and the IRD VAT page: 15% from 1 September 2022.
    [Fact]
    public void FifteenPercentStarts_OnFirstSeptember2022()
    {
        TaxPartRule part = Rules.Part("lk-vat")!;

        Assert.Equal(15m, part.PercentOn(new DateTime(2022, 9, 1)));
        Assert.Equal(15m, part.PercentOn(new DateTime(2022, 9, 30)));
    }

    [Fact]
    public void StandardCode_IsTheDefaultSaleCode()
    {
        TaxCodeRule code = Rules.Code("standard")!;

        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.True(code.IsDefault);
        Assert.Equal("lk-vat", Assert.Single(code.Parts).PartId);
    }

    // PN 2025-01 p.2 and Act s7: exports and services consumed abroad are zero-rated.
    [Fact]
    public void ZeroRatedAndExportCodes()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("export")!.Treatment);
        Assert.False(Rules.Code("export")!.ForPurchases);
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);
    }

    // Act First Schedule Part III PDF pp.161-164: education, healthcare and prescription medicines are exempt.
    [Theory]
    [InlineData("education", "education")]
    [InlineData("healthcare", "healthcare")]
    [InlineData("medicine", "medicine")]
    public void ExemptProductKinds(string codeId, string kind)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Equal(kind, code.ProductKind);
        Assert.Empty(code.Parts);
    }

    [Fact]
    public void GenericExemptAndNoTaxCodes()
    {
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("exempt")!.Treatment);
        Assert.Equal(TaxTreatment.OutOfScope, Rules.Code("none")!.Treatment);
    }

    // Act s22(6)(i) PDF p.58: no input tax on motor vehicles.
    [Fact]
    public void VehiclePurchase_NothingClaimable()
    {
        TaxCodeRule code = Rules.Code("vehicles")!;

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal("vehicles", code.PurchaseKind);
        Assert.Equal(0m, Assert.Single(code.Parts).ClaimableShare);
        Assert.False(code.ForSales);
    }

    // PN 2026-03 p.2 s25N: a non-resident's e-platform services are not charged to a registered recipient.
    [Fact]
    public void ForeignSellers()
    {
        ForeignSellerRule rule = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.DigitalOnly, rule.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.NotOwed, rule.ServicesToBusinesses);
    }

    // Act s7 zero-rates services consumed abroad; the buyer's place decides the supply.
    [Fact]
    public void PlaceOfSupply_CustomerForGoodsAndServices_NoReverseCharge()
    {
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Services);
        Assert.Null(Rules.PlaceOfSupply.ImportedServicesCode);
    }

    [Fact]
    public void NoSimplifiedSchemeAndNoCashBasis()
    {
        // PN 2025-01 p.1: the Simplified VAT Scheme ended on 1 October 2025.
        FilingMethodRule method = Assert.Single(Rules.FilingMethods, m => m.Base != FilingMethodRule.Turnover);

        Assert.Equal(FilingMethodKind.Regular, method.Kind);
        Assert.False(method.CashBasisAllowed);
    }

    [Fact]
    public void FrequenciesAreMonthlyOrQuarterly()
    {
        TaxAgencyRule agency = Rules.Agency("lk-ird")!;

        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly], agency.Frequencies);
    }

    // IRD VAT page: the return is due by the end of the month after the period, and Act s26(1) PDF p.84 has the tax paid by the 20th of each next month.
    [Fact]
    public void DueDates_2027()
    {
        Assert.Equal(SalesTaxFrequency.Monthly, Rules.Agency("lk-ird")!.DefaultFrequency);
        Assert.Equal(new DateTime(2027, 2, 28), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 1, 31), Due(SalesTaxFrequency.Monthly, new DateTime(2026, 12, 31)));
        Assert.Equal(new DateTime(2027, 4, 30), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2028, 1, 31), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 12, 31)));
        Assert.All(Rules.Agency("lk-ird")!.Due, d => Assert.Equal(20, d.MonthlyPayments!.Day));
    }

    // PN 2026-03 p.1: LKR 60 million over twelve months (or LKR 15 million in a quarter).
    [Fact]
    public void RegistrationThreshold()
    {
        ThresholdRule threshold = Rules.Thresholds.Single(t => t.AgencyId == "lk-ird");

        Assert.Equal(60_000_000m, threshold.Amount);
        Assert.Equal("LKR", threshold.Currency);
        Assert.Equal(ThresholdRule.Previous12Months, threshold.Basis);
        Assert.Equal("lk-ird", threshold.AgencyId);
        Assert.Contains("15 million", threshold.Text);
    }

    // IRD notice PN/SSCL/2021-01: 2.5% of turnover, liable on 100%, 85%, 50% or 25% of it by business type.
    [Fact]
    public void Sscl_RatesByBusinessType()
    {
        FilingMethodRule sscl = Rules.FilingMethods.Single(m => m.Id == "sscl");

        Assert.Equal(FilingMethodKind.PercentOfSales, sscl.Kind);
        Assert.Equal(FilingMethodRule.Turnover, sscl.Base);
        Assert.Equal(2.5m, sscl.Rates.Single(r => r.Option == "services").Percent);
        Assert.Equal(2.125m, sscl.Rates.Single(r => r.Option == "manufacture").Percent);
        Assert.Equal(1.25m, sscl.Rates.Single(r => r.Option == "trade").Percent);
        Assert.Equal(0.625m, sscl.Rates.Single(r => r.Option == "distributor").Percent);
        Assert.Equal(new[] { "sscl" }, Rules.Agency("lk-sscl")!.FilingMethods);
    }

    // SSCL Amendment Act 10 of 2026: liable from 1 July 2026 above LKR 36 million over four quarters.
    [Fact]
    public void Sscl_Threshold()
    {
        ThresholdRule threshold = Rules.Thresholds.Single(t => t.AgencyId == "lk-sscl");

        Assert.Equal(36_000_000m, threshold.Amount);
        Assert.Equal(ThresholdRule.Previous12Months, threshold.Basis);
    }

    [Fact]
    public void CountrySettings()
    {
        Assert.Equal("LKR", Rules.Currency);
        Assert.Null(Rules.MemberOf);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
