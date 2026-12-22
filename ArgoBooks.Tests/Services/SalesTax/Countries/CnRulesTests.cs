using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class CnRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("CN");

    private static decimal Percent(string text) => decimal.Parse(text, CultureInfo.InvariantCulture);

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private static TaxPartRule OnlyPart(string codeId)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"CN has no code {codeId}.");
        return Rules.Part(Assert.Single(code.Parts).PartId)!;
    }

    private static decimal TaxOn(string codeId, decimal amount, DateTime date) =>
        Round(amount * OnlyPart(codeId).PercentOn(date)!.Value / 100m);

    private static TaxCodeRule SalesCodeFor(string productKind) =>
        Rules.Codes.Single(c => c.ForSales && c.ProductKind == productKind);

    private static FilingMethodRule SmallScale => Rules.FilingMethods.Single(m => m.Id == "small-scale");

    private static SchemeRateRule SmallScaleRow(DateTime date) =>
        SmallScale.Rates.Where(r => r.From <= date).MaxBy(r => r.From)!;

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("cn-sta")!.Due.Single(d => d.Frequency == frequency);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        DateTime monthEnd = month.AddMonths(1).AddDays(-1);
        return rule.Rule switch
        {
            DueRule.EndOfMonth => monthEnd.AddDays(rule.Days ?? 0),
            DueRule.DayOfMonth => month.AddDays(Math.Min(rule.Day!.Value, monthEnd.Day) - 1),
            _ => periodEnd.AddDays(rule.Days ?? 0),
        };
    }

    [Fact(DisplayName = "VAT Law art. 10(1): goods sale of 100.00 at 13% owes 13.00 to the State Taxation Administration")]
    public void StandardSale()
    {
        TaxCodeRule standard = Rules.Codes.Single(c => c.IsDefault && c.ForSales);

        Assert.Equal(TaxTreatment.Standard, standard.Treatment);
        Assert.Equal(13.00m, TaxOn(standard.Id, 100.00m, SaleDate));
        Assert.Equal("cn-sta", OnlyPart(standard.Id).AgencyId);
        Assert.Equal("CNY", Rules.Currency);
    }

    [Theory(DisplayName = "MOF/STA/GAC 2019 No. 39 parts 1 and 9: 16% became 13% and 10% became 9% from 2019-04-01, unchanged by VAT Law art. 10 from 2026-01-01")]
    [InlineData("cn-vat-13", "2019-04-01", "13")]
    [InlineData("cn-vat-13", "2025-12-31", "13")]
    [InlineData("cn-vat-13", "2026-01-01", "13")]
    [InlineData("cn-vat-9", "2019-04-01", "9")]
    [InlineData("cn-vat-9", "2025-12-31", "9")]
    [InlineData("cn-vat-9", "2026-01-01", "9")]
    public void ThirteenAndNinePercent_FromApril2019(string partId, string date, string percent)
    {
        DateTime day = DateTime.Parse(date, CultureInfo.InvariantCulture);

        Assert.Equal(Percent(percent), Rules.Part(partId)!.PercentOn(day));
    }

    [Theory(DisplayName = "MOF/STA/GAC 2019 No. 39: on 2019-03-31, the day before, the old 16% and 10% applied, which the file does not carry")]
    [InlineData("cn-vat-13")]
    [InlineData("cn-vat-9")]
    public void ThirteenAndNinePercent_NotBeforeApril2019(string partId)
    {
        Assert.Null(Rules.Part(partId)!.PercentOn(new DateTime(2019, 3, 31)));
    }

    [Theory(DisplayName = "Caishui [2016] No. 36 attachment 1 art. 15(1): services and intangibles at 6% nationwide from 2016-05-01, kept by VAT Law art. 10(3)")]
    [InlineData("2016-05-01", "6")]
    [InlineData("2019-04-01", "6")]
    [InlineData("2025-12-31", "6")]
    [InlineData("2026-01-01", "6")]
    public void SixPercent_FromMay2016(string date, string percent)
    {
        DateTime day = DateTime.Parse(date, CultureInfo.InvariantCulture);

        Assert.Equal(Percent(percent), Rules.Part("cn-vat-6")!.PercentOn(day));
    }

    [Fact(DisplayName = "Caishui [2016] No. 36: on 2016-04-30, the day before, many of these services still paid business tax, so the file has no 6% rate")]
    public void SixPercent_NotBeforeMay2016()
    {
        Assert.Null(Rules.Part("cn-vat-6")!.PercentOn(new DateTime(2016, 4, 30)));
    }

    [Fact(DisplayName = "MOF/STA/GAC 2019 No. 39, worked by hand: a goods sale of 2,000.00 on 2019-04-01 owes 260.00 at 13%, and a transport sale of 2,000.00 owes 180.00 at 9%")]
    public void FirstDayOf2019Rates_HandCase()
    {
        var day = new DateTime(2019, 4, 1);

        Assert.Equal(260.00m, TaxOn("vat-13", 2000.00m, day));
        Assert.Equal(180.00m, TaxOn("transport-9", 2000.00m, day));
    }

    [Fact(DisplayName = "VAT Law art. 29 and 32: one national tax, so a sale to another province uses the same code and agency")]
    public void SaleToAnotherRegion_SameCodeAndAgency()
    {
        Assert.Single(Rules.Agencies);
        Assert.Null(Rules.Agencies[0].Region);
        Assert.All(Rules.Codes, c => Assert.Null(c.Region));
        Assert.All(Rules.Parts, p => Assert.Null(p.AgencyForHomeRegion));
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
    }

    [Theory(DisplayName = "VAT Law art. 10(2): 9% on farm produce, books, newspapers, transport, property sales and property rental")]
    [InlineData("groceries")]
    [InlineData("books")]
    [InlineData("newspapers")]
    [InlineData("passengerTransport")]
    [InlineData("land")]
    [InlineData("residentialRent")]
    public void NinePercentKinds(string kind)
    {
        TaxCodeRule code = SalesCodeFor(kind);

        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal(9.00m, TaxOn(code.Id, 100.00m, SaleDate));
    }

    [Theory(DisplayName = "VAT Law art. 10(3): 6% on other services, such as catering, hotels, finance, insurance and IT")]
    [InlineData("restaurantMeals")]
    [InlineData("accommodation")]
    [InlineData("financialServices")]
    [InlineData("insurance")]
    [InlineData("digitalServices")]
    public void SixPercentKinds(string kind)
    {
        TaxCodeRule code = SalesCodeFor(kind);

        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal(6.00m, TaxOn(code.Id, 100.00m, SaleDate));
    }

    [Fact(DisplayName = "VAT Law art. 10: general 9% and 6% codes for sales the kinds don't cover")]
    public void GeneralReducedCodes()
    {
        Assert.Equal(9.00m, TaxOn("vat-9", 100.00m, SaleDate));
        Assert.Equal(6.00m, TaxOn("vat-6", 100.00m, SaleDate));
    }

    [Theory(DisplayName = "VAT Law art. 24(2) and (8): medical services and school education are exempt")]
    [InlineData("healthcare")]
    [InlineData("education")]
    public void ExemptKinds(string kind)
    {
        TaxCodeRule code = SalesCodeFor(kind);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
    }

    [Fact(DisplayName = "VAT Law art. 10(4)-(5), Regulations art. 9, Announcement 2026 No. 11: exports zero-rated, listed services abroad zero-rated or exempt")]
    public void ZeroRatedAndExemptCrossBorder()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("exempt")!.Treatment);

        TaxCodeRule export = Rules.Code(Rules.PlaceOfSupply.ExportCode)!;
        Assert.Equal(TaxTreatment.ZeroRated, export.Treatment);
        Assert.False(export.ForPurchases);

        TaxCodeRule zero = Rules.Code("services-abroad-zero")!;
        Assert.Equal(TaxTreatment.ZeroRated, zero.Treatment);
        Assert.False(zero.ForPurchases);

        TaxCodeRule exempt = Rules.Code("services-abroad-exempt")!;
        Assert.Equal(TaxTreatment.Exempt, exempt.Treatment);
        Assert.False(exempt.ForPurchases);
    }

    [Fact(DisplayName = "VAT Law art. 22(5): VAT on catering bought is not deductible")]
    public void Meals_NotClaimable()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == "meals");

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.False(code.ForSales);
        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal(0m, part.ClaimableShare);
        Assert.Equal(6m, Rules.Part(part.PartId)!.PercentOn(SaleDate));
    }

    [Fact(DisplayName = "VAT Law art. 22(5): VAT on entertainment bought is not deductible")]
    public void Entertainment_NotClaimable()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == "entertainment");

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.False(code.ForSales);
        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal(0m, part.ClaimableShare);
        Assert.Equal(6m, Rules.Part(part.PartId)!.PercentOn(SaleDate));
    }

    [Fact(DisplayName = "VAT Law art. 22(4) with Regulations art. 20: gifts for business hospitality are personal consumption, not deductible")]
    public void Gifts_NotClaimable()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == "gifts");

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.False(code.ForSales);
        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal(0m, part.ClaimableShare);
        Assert.Equal(13m, Rules.Part(part.PartId)!.PercentOn(SaleDate));
    }

    [Fact(DisplayName = "VAT Law art. 22: travel, fuel, vehicles and phones are fully deductible, so they need no code of their own")]
    public void OtherPurchaseKinds_FullyClaimable()
    {
        Assert.DoesNotContain(Rules.Codes, c => c.PurchaseKind is "travel" or "fuel" or "vehicles" or "phone" or "capital");
        Assert.All(Rules.Parts, p => Assert.Equal(1m, p.ClaimableShare));
    }

    [Fact(DisplayName = "VAT Law art. 15: the buyer withholds 6% on services of 10,000.00 bought from abroad, 600.00, deductible under Regulations art. 12(3)")]
    public void ImportedServices_Withheld()
    {
        TaxCodeRule code = Rules.Code(Rules.PlaceOfSupply.ImportedServicesCode!)!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(600.00m, TaxOn(code.Id, 10000.00m, SaleDate));
        Assert.Null(Assert.Single(code.Parts).ClaimableShare);
        Assert.Equal(1m, OnlyPart(code.Id).ClaimableShare);
    }

    [Theory(DisplayName = "VAT Law art. 15 and 10: withholding at 9% and 13% for services taxed at those rates")]
    [InlineData("reverse-charge-9", "9.00")]
    [InlineData("reverse-charge-13", "13.00")]
    public void ImportedServices_OtherRates(string codeId, string tax)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(Percent(tax), TaxOn(codeId, 100.00m, SaleDate));
    }

    [Fact(DisplayName = "VAT Law art. 15: foreign sellers don't register; Chinese buyers withhold")]
    public void ForeignSellers()
    {
        ForeignSellerRule foreign = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.NotOwed, foreign.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.NotOwed, foreign.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, foreign.ServicesToBusinesses);
    }

    [Fact(DisplayName = "Announcement 2026 No. 10 part 3(3)6 and STA 2026 No. 4 part 4: small-scale taxpayers invoice at 1%")]
    public void SmallScaleCode()
    {
        TaxCodeRule code = Rules.Code("small-scale")!;

        Assert.False(code.IsDefault);
        Assert.Equal("cn-vat-small", Assert.Single(code.Parts).PartId);
        Assert.Equal(1.00m, TaxOn("small-scale", 100.00m, SaleDate));
        Assert.Equal("cn-sta", OnlyPart("small-scale").AgencyId);
    }

    [Theory(DisplayName = "Jiangsu small-scale filing guide note 10 and 2026 No. 10: 1% from 2023-01-01 to 2027-12-31, the law's 3% after")]
    [InlineData("2023-01-01", "1")]
    [InlineData("2026-01-01", "1")]
    [InlineData("2027-12-31", "1")]
    [InlineData("2028-01-01", "3")]
    public void SmallScaleRateChange(string date, string percent)
    {
        DateTime day = DateTime.Parse(date, CultureInfo.InvariantCulture);

        Assert.Equal(Percent(percent), Rules.Part("cn-vat-small")!.PercentOn(day));
        Assert.Equal(Percent(percent), SmallScaleRow(day).Percent);
    }

    [Fact(DisplayName = "Announcement 2026 No. 10 part 3(3)6 and STA 2026 No. 4 part 4: a small-scale taxpayer invoices its sales at the 1% levy rate, so the method starts sales on the small-scale code")]
    public void SmallScaleMethod_StartsSalesOnSmallScaleCode()
    {
        Assert.Equal("small-scale", SmallScale.DefaultSalesCode);
        Assert.Null(Rules.FilingMethods.Single(m => m.Id == "regular").DefaultSalesCode);
    }

    [Theory(DisplayName = "STA 2026 No. 4 part 4: a home sale by a small-scale taxpayer gets the 1% code, by a general taxpayer the 13% code (VAT Law art. 10(1))")]
    [InlineData("small-scale", "CN:small-scale")]
    [InlineData("regular", "CN:vat-13")]
    public void HomeSale_CodeFollowsTheFilingMethod(string method, string expected)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "China";
        data.Settings.Localization.Currency = "CNY";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "reg-1", Country = "CN", AgencyId = "cn-sta", Frequency = SalesTaxFrequency.Quarterly, IsHome = true, FilingMethodId = method
        });
        var customer = new Customer { Id = "cus-1", Address = new Address { Country = "China", State = "" } };
        data.Customers.Add(customer);
        SalesTaxRulesService rules = SalesTaxTestRules.Service("CN");

        TaxChoice choice = new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules)
            .ForSale(new SaleContext(SaleDate, customer.Id, null, false));

        Assert.Equal(expected, choice.CodeId);
        Assert.False(choice.Unregistered);
        Assert.Equal("cn-sta", choice.OwedToAgencyId);
    }

    [Fact(DisplayName = "VAT Law art. 8 and 14: the small-scale simplified method is sales before tax times the levy rate, with no input tax")]
    public void SmallScaleMethod()
    {
        FilingMethodRule method = SmallScale;

        Assert.Equal(FilingMethodKind.PercentOfSales, method.Kind);
        Assert.Equal(FilingMethodRule.TaxExcluded, method.Base);
        Assert.False(method.ClaimsCapitalPurchases);
        Assert.Null(method.CreditPercent);
        Assert.Null(method.FirstYearReductionPoints);
        Assert.All(method.Rates, r => Assert.Equal("cn-vat-small", r.PartId));
        Assert.Contains("small-scale", Rules.Agency("cn-sta")!.FilingMethods);
    }

    [Fact(DisplayName = "STA 2026 No. 4 interpretation case 2, worked by hand: March sales of 100,500 reach the 100,000 threshold, and the 90,500 that is not property rent owes 905.00 at 1% (2026 No. 10 part 3(3)6, regs art. 7)")]
    public void SmallScale_ThresholdCase_NonRentPartTaxed()
    {
        var march = new DateTime(2026, 3, 31);
        decimal design = 90000m, consulting = 500m, rent = 10000m;

        Assert.True(design + consulting + rent >= 100000m);
        Assert.Equal(905.00m, Round((design + consulting) * SmallScaleRow(march).Percent / 100m));
    }

    [Fact(DisplayName = "Announcement 2026 No. 10 part 3(4)3, worked by hand: 101,000.00 with tax is 100,000.00 of sales and 1,000.00 of VAT at 1%")]
    public void SmallScale_HandCase_TaxIncludedPrice()
    {
        decimal percent = SmallScaleRow(SaleDate).Percent;
        decimal sales = Round(101000.00m / (1m + percent / 100m));

        Assert.Equal(100000.00m, sales);
        Assert.Equal(1000.00m, Round(sales * percent / 100m));
    }

    [Fact(DisplayName = "VAT Law art. 11 and 14, worked by hand: quarterly sales of 412,345.67 in Q1 2028 owe 12,370.37 at the 3% levy rate")]
    public void SmallScale_HandCase_After2027()
    {
        var quarterEnd = new DateTime(2028, 3, 31);

        Assert.Equal(12370.37m, Round(412345.67m * SmallScaleRow(quarterEnd).Percent / 100m));
    }

    [Fact(DisplayName = "Announcement 2026 No. 10 part 1: small-scale sales within CNY 100,000 a month or 300,000 a quarter are exempt")]
    public void SmallScale_ThresholdExemptCode()
    {
        TaxCodeRule code = Rules.Code("small-scale-exempt")!;

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
        Assert.False(code.ForPurchases);
        Assert.Contains("100,000", code.Name);
        Assert.Contains("300,000", code.Name);
    }

    [Fact(DisplayName = "VAT Law art. 30: monthly returns are due 15 days after the month ends")]
    public void MonthlyDueDates()
    {
        Assert.Equal(new DateTime(2027, 2, 15), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 3, 15), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 2, 28)));
        Assert.Equal(new DateTime(2027, 12, 15), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 11, 30)));
    }

    [Fact(DisplayName = "VAT Law art. 30: quarterly returns are due 15 days after the quarter ends")]
    public void QuarterlyDueDates()
    {
        Assert.Equal(new DateTime(2027, 4, 15), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 7, 15), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2028, 1, 15), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 12, 31)));
    }

    [Fact(DisplayName = "VAT Law art. 30 and Regulations art. 43: monthly or quarterly periods")]
    public void Frequencies()
    {
        TaxAgencyRule agency = Rules.Agency("cn-sta")!;

        Assert.Equal(new[] { SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly }, agency.Frequencies.OrderBy(f => f));
        Assert.Equal(SalesTaxFrequency.Monthly, agency.DefaultFrequency);
        Assert.Equal("CNY", agency.Currency);
    }

    [Fact(DisplayName = "VAT Law art. 4: home sale taxed at home, export zero-rated, services abroad from a Chinese seller in scope")]
    public void PlaceOfSupply()
    {
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;

        Assert.Equal(PlaceOfSupplyRule.Customer, place.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, place.Services);
        Assert.Equal("export", place.ExportCode);
        Assert.Equal("services-abroad-exempt", place.BusinessServicesAbroadCode);
        Assert.Equal("vat-13", Rules.Codes.Single(c => c.IsDefault && c.ForSales).Id);
        Assert.Empty(place.Exceptions);
    }

    [Fact(DisplayName = "VAT Law art. 28: tax falls due on payment, the right to payment or the invoice, so there is no cash basis")]
    public void NoCashBasis()
    {
        FilingMethodRule regular = Rules.FilingMethods.Single(m => m.Id == "regular");

        Assert.Equal(FilingMethodKind.Regular, regular.Kind);
        Assert.True(regular.IsDefault);
        Assert.All(Rules.FilingMethods, m => Assert.False(m.CashBasisAllowed));
    }

    [Fact(DisplayName = "Regulations art. 16: a 113.00 tax-included price is 100.00 of sales and 13.00 of VAT")]
    public void PricesIncludeTax()
    {
        Assert.True(Rules.PricesIncludeTax);
        decimal rate = OnlyPart("vat-13").PercentOn(SaleDate)!.Value;
        decimal sales = Round(113.00m / (1m + rate / 100m));

        Assert.Equal(100.00m, sales);
        Assert.Equal(13.00m, 113.00m - sales);
    }

    [Fact(DisplayName = "VAT Law art. 9 and Regulations art. 36: general taxpayer registration above CNY 5,000,000 a year")]
    public void RegistrationThreshold()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal("cn-sta", threshold.AgencyId);
        Assert.Equal(5_000_000m, threshold.Amount);
        Assert.Equal("CNY", threshold.Currency);
        Assert.Null(threshold.Region);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
        Assert.Equal(new DateTime(2026, 12, 21), Rules.CheckedOn);
        Assert.Equal(new DateTime(2027, 12, 21), Rules.ReviewBy);
    }
}
