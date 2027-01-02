using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class ZwRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("ZW");

    private static decimal Tax(decimal amount, DateTime date) =>
        Math.Round(amount * Rules.Part("zw-vat")!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero);

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("zw-zimra")!.Due.Single(d => d.Frequency == frequency);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        int lastDay = DateTime.DaysInMonth(month.Year, month.Month);
        return month.AddDays(Math.Min(rule.Day!.Value, lastDay) - 1);
    }

    [Fact(DisplayName = "Standard sale: 15.5% of 3,000.00 is 465.00 (ZIMRA Public Notice 7 of 2026, Taxpayer M)")]
    public void StandardSale_NoticeExample() => Assert.Equal(465.00m, Tax(3000.00m, new DateTime(2026, 1, 15)));

    [Fact(DisplayName = "Standard sale: 15.5% of 1,000.00 is 155.00 (ZIMRA Public Notice 7 of 2026, Taxpayer G)")]
    public void StandardSale_SecondNoticeExample() => Assert.Equal(155.00m, Tax(1000.00m, new DateTime(2026, 1, 20)));

    [Fact(DisplayName = "Standard sale in 2027: 15.5% of 200.00 is 31.00 (rate in Public Notice 34 of 2026)")]
    public void StandardSale_In2027() => Assert.Equal(31.00m, Tax(200.00m, new DateTime(2027, 3, 1)));

    [Fact(DisplayName = "Rate change: 15% the day before 1 January 2026 (Public Notice 7 of 2026, 2,000.00 gives 300.00)")]
    public void RateChange_DayBefore()
    {
        Assert.Equal(15m, Rules.Part("zw-vat")!.PercentOn(new DateTime(2025, 12, 31)));
        Assert.Equal(300.00m, Tax(2000.00m, new DateTime(2025, 12, 31)));
    }

    [Fact(DisplayName = "Earlier date: 15% in 2024 (ZIMRA Mechanics of VAT, 15% before the 1 January 2026 change; 1,000.00 gives 150.00)")]
    public void EarlierDate_Is15Percent()
    {
        Assert.Equal(15m, Rules.Part("zw-vat")!.PercentOn(new DateTime(2024, 6, 15)));
        Assert.Equal(150.00m, Tax(1000.00m, new DateTime(2024, 6, 15)));
    }

    [Fact(DisplayName = "Rate change: 15.5% on 1 January 2026 (Public Notice 7 of 2026)")]
    public void RateChange_DayOf()
    {
        Assert.Equal(15.5m, Rules.Part("zw-vat")!.PercentOn(new DateTime(2026, 1, 1)));
        Assert.Equal(310.00m, Tax(2000.00m, new DateTime(2026, 1, 1)));
    }

    [Fact(DisplayName = "Standard code is the default sales code and owes VAT to ZIMRA")]
    public void StandardCode()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.IsDefault && c.ForSales);
        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal("zw-vat", part.PartId);
        Assert.Equal("zw-zimra", Rules.Part("zw-vat")!.AgencyId);
    }

    [Fact(DisplayName = "Zero-rated and exempt codes carry no tax (VAT Act ss.10 and 11)")]
    public void ZeroAndExempt()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("exempt")!.Treatment);
        Assert.Empty(Rules.Code("zero")!.Parts);
        Assert.Empty(Rules.Code("exempt")!.Parts);
    }

    [Theory(DisplayName = "Exempt kinds: medical (s.11(h)), education (s.11(g)), financial (s.11(a)), dwelling letting (s.11(c))")]
    [InlineData("healthcare")]
    [InlineData("education")]
    [InlineData("financialServices")]
    [InlineData("residentialRent")]
    public void ExemptKinds(string kind)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == kind);
        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
    }

    [Theory(DisplayName = "Entertainment and meals: no input tax claim (VAT Act s.16(2)(a), definition of entertainment in s.2)")]
    [InlineData("entertainment")]
    [InlineData("meals")]
    public void EntertainmentNotClaimable(string kind)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == kind);
        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal("zw-vat", part.PartId);
        Assert.Equal(0m, part.ClaimableShare);
        Assert.False(code.ForSales);
    }

    [Fact(DisplayName = "Export of goods is zero-rated (VAT Act s.10(1)(a))")]
    public void ExportCode()
    {
        TaxCodeRule code = Rules.Code(Rules.PlaceOfSupply.ExportCode)!;
        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.False(code.ForPurchases);
    }

    [Fact(DisplayName = "Services for a non-resident outside Zimbabwe are zero-rated (VAT Act s.10(2)(l))")]
    public void ServicesAbroadCode()
    {
        TaxCodeRule code = Rules.Code(Rules.PlaceOfSupply.BusinessServicesAbroadCode!)!;
        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.False(code.ForPurchases);
    }

    [Fact(DisplayName = "Imported services: the recipient pays the VAT, 15.5% of 1,000.00 is 155.00 (VAT Act s.13(1), Public Notice 5 of 2026)")]
    public void ImportedServicesReverseCharge()
    {
        TaxCodeRule code = Rules.Code(Rules.PlaceOfSupply.ImportedServicesCode!)!;
        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal("zw-vat", Assert.Single(code.Parts).PartId);
        Assert.Equal(155.00m, Tax(1000.00m, new DateTime(2027, 5, 10)));
    }

    [Fact(DisplayName = "Foreign sellers: digital services to consumers owe VAT, business services are reverse charged (Public Notice 5 of 2026)")]
    public void ForeignSellers()
    {
        ForeignSellerRule sellers = Rules.ForeignSellers!;
        Assert.Equal(ForeignSellerRule.DigitalOnly, sellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, sellers.ServicesToBusinesses);
        Assert.Equal(ForeignSellerRule.NotOwed, sellers.GoodsToConsumers);
    }

    [Fact(DisplayName = "Place of supply follows the customer (VAT Act s.10 exports and s.13 imported services)")]
    public void PlaceOfSupply()
    {
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Services);
    }

    [Fact(DisplayName = "Registration threshold is US$25,000 over 12 months (ZIMRA Mechanics of VAT)")]
    public void Threshold()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);
        Assert.Equal(25000m, threshold.Amount);
        Assert.Equal("USD", threshold.Currency);
        Assert.Equal(ThresholdRule.Previous12Months, threshold.Basis);
        Assert.Equal("zw-zimra", threshold.AgencyId);
    }

    [Fact(DisplayName = "Agency files monthly or every two months (ZIMRA FAQ, VAT category)")]
    public void Frequencies()
    {
        TaxAgencyRule agency = Rules.Agency("zw-zimra")!;
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.TwoMonthly], agency.Frequencies.OrderBy(f => f));
    }

    [Fact(DisplayName = "Monthly return for January 2027 is due 10 February 2027 (Public Notice 34 of 2026: period ended 31 May due 10 June)")]
    public void DueMonthly()
    {
        Assert.Equal(new DateTime(2027, 2, 10), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 1, 10), Due(SalesTaxFrequency.Monthly, new DateTime(2026, 12, 31)));
        Assert.Equal(new DateTime(2027, 6, 10), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 5, 31)));
    }

    [Fact(DisplayName = "Two-monthly return for the period ended 31 March 2027 is due 10 April 2027 (Public Notice 11 of 2026: period ended 31 January due 10 February)")]
    public void DueTwoMonthly()
    {
        Assert.Equal(new DateTime(2027, 4, 10), Due(SalesTaxFrequency.TwoMonthly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 2, 10), Due(SalesTaxFrequency.TwoMonthly, new DateTime(2027, 1, 31)));
    }

    [Fact(DisplayName = "Regular method only, invoice basis (VAT Act s.14(2))")]
    public void FilingMethods()
    {
        FilingMethodRule method = Assert.Single(Rules.FilingMethods);
        Assert.Equal(FilingMethodKind.Regular, method.Kind);
        Assert.False(method.CashBasisAllowed);
    }

    [Theory(DisplayName = "ZIMRA Public Notice 24 of 2022 and VAT Act s.38(4): tax is paid in the currency of the transaction, so a business keeping its books in US dollars pays ZIMRA in US dollars")]
    [InlineData("USD", "USD")]
    [InlineData("ZWG", "ZWG")]
    [InlineData("EUR", "ZWG")]
    public void PaidInTheCurrencyOfTrade(string bookCurrency, string expected)
    {
        var data = new CompanyData();
        data.Settings.Localization.Currency = bookCurrency;
        var reg = new TaxRegistration { Id = "zw", Country = "ZW", AgencyId = "zw-zimra", IsHome = true };
        data.Settings.Company.SalesTaxRegistrations.Add(reg);

        Assert.Equal(["USD"], Rules.Agency("zw-zimra")!.PaidInCurrencies!);
        Assert.Equal(expected, SalesTaxRegistrations.CurrencyOf(data, reg, SalesTaxTestRules.Service("ZW")));
    }

    [Fact]
    public void ValidatorPasses() => Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
}
