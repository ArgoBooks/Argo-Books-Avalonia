using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

[Collection("ExchangeRateSingleton")]
public class JpRulesTests
{
    private const string SoleProprietor = "Sole Proprietorship";

    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("JP");

    private static TaxCodeRule Code(string id) => Rules.Code(id) ?? throw new InvalidOperationException($"JP has no code {id}.");

    private static decimal Tax(string codeId, decimal amount, DateTime? date = null)
    {
        TaxCodeRule code = Code(codeId);
        return code.Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(date ?? SaleDate)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static decimal Share(TaxCodeRule code, string partId) =>
        code.Parts.Single(p => p.PartId == partId).ClaimableShare ?? Rules.Part(partId)!.ClaimableShare;

    private static DateTime? Due(SalesTaxFrequency frequency, DateTime periodEnd, string? businessType = null) =>
        SalesTaxDueDates.For(Rules, "jp-nta", periodEnd, frequency, businessType);

    private static (CompanyData Data, TaxCodeChooser Chooser) Japanese()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Japan";
        data.Settings.Company.ProvinceState = "Tokyo";
        data.Settings.Localization.Currency = "JPY";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = Guid.NewGuid().ToString("N"), Country = "JP", AgencyId = "jp-nta", IsHome = true, Frequency = SalesTaxFrequency.Yearly
        });
        SalesTaxRulesService rules = SalesTaxTestRules.Service("JP");
        return (data, new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules));
    }

    private static string AddCustomer(CompanyData data, string country, string? state = null, string? taxNumber = null)
    {
        var customer = new Customer
        {
            Id = "cus-" + (data.Customers.Count + 1), Address = new Address { Country = country, State = state ?? string.Empty }, TaxNumber = taxNumber
        };
        data.Customers.Add(customer);
        return customer.Id;
    }

    // No.6303: 10% in all (7.8% national + 2.2% local) from 2019-10-01; 10% of 10,000 yen is 1,000.
    [Fact]
    public void StandardSale()
    {
        TaxCodeRule code = Code("standard");

        Assert.True(code.IsDefault);
        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.Equal("jp-nta", Rules.Part(Assert.Single(code.Parts).PartId)!.AgencyId);
        Assert.Equal(1000m, Tax("standard", 10000m));
        Assert.Equal(10m, Rules.Part("jp-ct")!.PercentOn(new DateTime(2019, 10, 1)));
    }

    // No.6102 and No.6303 note 2: 8% on food other than alcohol and eating in, and on newspapers delivered twice a week or more on subscription.
    [Fact]
    public void ReducedRate_FoodAndNewspapers()
    {
        TaxCodeRule food = Assert.Single(Rules.Codes, c => c.ProductKind == "groceries" && c.ForSales);
        TaxCodeRule newspapers = Assert.Single(Rules.Codes, c => c.ProductKind == "newspapers" && c.ForSales);

        Assert.Equal(TaxTreatment.Reduced, food.Treatment);
        Assert.Equal(TaxTreatment.Reduced, newspapers.Treatment);
        Assert.Equal(800m, Tax(food.Id, 10000m, new DateTime(2027, 3, 31)));
        Assert.Equal(800m, Tax(newspapers.Id, 10000m, new DateTime(2027, 3, 31)));
        Assert.Equal(800m, Tax("reduced-8", 10000m, new DateTime(2027, 3, 31)));
    }

    // Leaflet p.1 and pamphlet p.3 (law 令和8年法律第102号): food is 1% from 2027-04-01 to 2029-03-31; pamphlet p.4: 8% again from 2029-04-01.
    [Fact]
    public void RateChange_FoodCutToOnePercentAndBack()
    {
        TaxCodeRule food = Code("food");

        Assert.Equal(800m, Tax(food.Id, 10000m, new DateTime(2027, 3, 31)));
        Assert.Equal(100m, Tax(food.Id, 10000m, new DateTime(2027, 4, 1)));
        Assert.Equal(100m, Tax(food.Id, 10000m, new DateTime(2029, 3, 31)));
        Assert.Equal(800m, Tax(food.Id, 10000m, new DateTime(2029, 4, 1)));
    }

    // Leaflet p.1 table: newspaper subscriptions stay at 8% and everything else at 10% while food is at 1%.
    [Fact]
    public void RateChange_NewspapersAndStandardUnchanged()
    {
        Assert.Equal(800m, Tax("newspapers", 10000m, new DateTime(2027, 4, 1)));
        Assert.Equal(1000m, Tax("standard", 10000m, new DateTime(2027, 4, 1)));
    }

    // Pamphlet p.4 section 2: food under a regular-supply contract made before 2027-01-01, or mail order shown before then, stays at 8% after 2027-04-01.
    [Fact]
    public void TransitionalFood_StaysAtEightPercent()
    {
        Assert.Equal(TaxTreatment.Reduced, Code("reduced-8").Treatment);
        Assert.Equal(800m, Tax("reduced-8", 10000m, new DateTime(2027, 4, 1)));
    }

    [Fact(DisplayName = "JP invoice, pamphlet p.3: 40,000 yen of food at 1% is 400 yen and 10,000 yen at 10% is 1,000 yen")]
    public void PamphletInvoiceExample()
    {
        DateTime april = new(2027, 4, 8);

        Assert.Equal(400m, Tax("food", 40000m, april));
        Assert.Equal(1000m, Tax("standard", 10000m, april));
    }

    // No.6201: land, financial services and insurance, public medical care, school tuition and residential rent are not taxed.
    [Theory]
    [InlineData("land")]
    [InlineData("financialServices")]
    [InlineData("insurance")]
    [InlineData("healthcare")]
    [InlineData("education")]
    [InlineData("residentialRent")]
    public void ExemptKinds(string kind)
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.ProductKind == kind);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
    }

    // No.6551: exports and services to non-residents are exempt from tax, with the input tax still claimable.
    [Fact]
    public void ExportAndExemptCodes()
    {
        TaxCodeRule export = Code("export");
        Assert.Equal(TaxTreatment.ZeroRated, export.Treatment);
        Assert.False(export.ForPurchases);
        Assert.Empty(export.Parts);
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);

        Assert.Equal(TaxTreatment.Exempt, Code("exempt").Treatment);
        Assert.Empty(Code("exempt").Parts);
    }

    // R8 leaflet (0026004-066_01): purchases from a supplier without invoice registration are 70% claimable from 2026-10-01; 70% of 10,000 yen tax is 7,000.
    [Fact]
    public void NoInvoicePurchases_SeventyPercentClaimable()
    {
        TaxCodeRule code = Code("no-invoice");
        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(0.7m, Share(code, "jp-ct"));
        Assert.Equal(7000m, Math.Round(Tax(code.Id, 100000m) * Share(code, "jp-ct"), 2, MidpointRounding.AwayFromZero));

        TaxCodeRule food = Code("no-invoice-food");
        Assert.Equal(TaxTreatment.PartlyClaimable, food.Treatment);
        Assert.False(food.ForSales);
        Assert.Equal(0.7m, Share(food, "jp-ct-food"));
    }

    // NTA invoice system page: 80% claimable for purchases to 2026-09-30, then 70%, 50% from 2028-10-01, 30% from 2030-10-01 and none from 2031-10-01.
    [Theory]
    [InlineData("no-invoice-80", "no-invoice-food-80", "0.8", "to 2026-09-30")]
    [InlineData("no-invoice", "no-invoice-food", "0.7", "2026-10-01 to 2028-09-30")]
    [InlineData("no-invoice-50", "no-invoice-food-50", "0.5", "2028-10-01 to 2030-09-30")]
    [InlineData("no-invoice-30", "no-invoice-food-30", "0.3", "2030-10-01 to 2031-09-30")]
    public void NoInvoicePurchases_EachStepHasItsDatedCode(string standardId, string foodId, string share, string dates)
    {
        Assert.Equal(decimal.Parse(share, System.Globalization.CultureInfo.InvariantCulture), Share(Code(standardId), "jp-ct"));
        Assert.Equal(decimal.Parse(share, System.Globalization.CultureInfo.InvariantCulture), Share(Code(foodId), "jp-ct-food"));
        Assert.Contains(dates, Code(standardId).Name);
        Assert.Contains(dates, Code(foodId).Name);
        Assert.False(Code(standardId).ForSales);
    }

    // No.6497 and No.6498: Japan limits input tax by the supplier's invoice registration, not by meals, entertainment or vehicles, so no purchase kind has its own code.
    [Fact]
    public void NoPurchaseKindIsRestricted()
    {
        Assert.DoesNotContain(Rules.Codes, c => c.PurchaseKind != null);
    }

    // No.6121 and No.6118: a Japanese business owes tax on business digital services bought from abroad (特定課税仕入れ) at 10%; 100,000 yen gives 10,000.
    [Fact]
    public void ReverseCharge_ImportedBusinessServices()
    {
        TaxCodeRule code = Code("reverse-charge");

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(10000m, Tax(code.Id, 100000m));

        // No.6118: the reverse charge is ignored at a 95% or higher taxable sales ratio and under simplified tax or the special rules, so no purchase starts with it.
        Assert.Null(Rules.PlaceOfSupply.ImportedServicesCode);
        Assert.Null(Rules.PlaceOfSupply.BusinessServicesAbroadCode);
    }

    [Fact]
    public void ForeignSellers()
    {
        // No.6118: business digital services from abroad are reverse charged; consumer digital services are filed by the foreign seller.
        Assert.Equal(ForeignSellerRule.NotOwed, Rules.ForeignSellers!.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, Rules.ForeignSellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, Rules.ForeignSellers.ServicesToBusinesses);
    }

    // No.6601: returns are due within 2 months after the period ends, so a company's year to 2027-03-31 is due 2027-05-31.
    [Fact]
    public void DueDates_YearlyCompany()
    {
        Assert.Equal(new DateTime(2027, 5, 31), Due(SalesTaxFrequency.Yearly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 2, 28), Due(SalesTaxFrequency.Yearly, new DateTime(2026, 12, 31)));
    }

    // No.6601: a sole proprietor's period that contains December 31 is due March 31.
    [Fact]
    public void DueDates_YearlySoleProprietor()
    {
        Assert.Equal(new DateTime(2027, 3, 31), Due(SalesTaxFrequency.Yearly, new DateTime(2026, 12, 31), SoleProprietor));
        Assert.Equal(new DateTime(2028, 3, 31), Due(SalesTaxFrequency.Yearly, new DateTime(2027, 12, 31), SoleProprietor));
    }

    // No.6601 table: quarterly periods are due 2 months after; a sole proprietor's Jan-Mar by May 31, Apr-Jun by Aug 31, Jul-Sep by Nov 30, Oct-Dec by March 31.
    [Fact]
    public void DueDates_Quarterly()
    {
        Assert.Equal(new DateTime(2027, 5, 31), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31), SoleProprietor));
        Assert.Equal(new DateTime(2027, 8, 31), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 6, 30), SoleProprietor));
        Assert.Equal(new DateTime(2027, 11, 30), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 9, 30), SoleProprietor));
        Assert.Equal(new DateTime(2028, 3, 31), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 12, 31), SoleProprietor));
        Assert.Equal(new DateTime(2027, 5, 31), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2028, 2, 29), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 12, 31)));
    }

    // No.6601 table: monthly periods are due 2 months after; a sole proprietor's December by March 31.
    [Fact]
    public void DueDates_Monthly()
    {
        Assert.Equal(new DateTime(2027, 3, 31), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 8, 31), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2028, 3, 31), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 12, 31), SoleProprietor));
        Assert.Equal(new DateTime(2028, 2, 29), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 12, 31)));
    }

    [Fact]
    public void Agency_FrequenciesAndMethods()
    {
        TaxAgencyRule agency = Rules.Agency("jp-nta")!;

        // No.6601: the taxable period is the calendar year or business year, shortened to three months or one month by election.
        Assert.Equal(new[] { SalesTaxFrequency.Yearly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.Monthly }, agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Yearly, agency.DefaultFrequency);
        Assert.Equal("JPY", agency.Currency);
        Assert.Equal(new[] { "regular", "simplified", "special" }, agency.FilingMethods);

        // No.6141: a small sole proprietor on the income tax cash basis may count sales and purchases when paid.
        FilingMethodRule regular = Rules.FilingMethods.Single(m => m.Id == "regular");
        Assert.True(regular.IsDefault);
        Assert.True(regular.CashBasisAllowed);
    }

    // No.6505: deemed purchase rates by business type, 90, 80, 70, 60, 50 and 40%, applied to the sales tax.
    [Fact]
    public void SimplifiedTax_Rates()
    {
        FilingMethodRule method = Rules.FilingMethods.Single(m => m.Id == "simplified");

        Assert.Equal(FilingMethodKind.DeemedPurchaseShare, method.Kind);
        Assert.Equal(FilingMethodRule.Tax, method.Base);
        Assert.Null(method.DominantShare);
        DateTime day = new(2027, 2, 15);
        Assert.Equal(90m, OptionPercent(method, "wholesale", day));
        Assert.Equal(80m, OptionPercent(method, "retail", day));
        Assert.Equal(70m, OptionPercent(method, "manufacturing", day));
        Assert.Equal(60m, OptionPercent(method, "other", day));
        Assert.Equal(50m, OptionPercent(method, "services", day));
        Assert.Equal(40m, OptionPercent(method, "real-estate", day));
    }

    private static decimal OptionPercent(FilingMethodRule method, string option, DateTime date) =>
        method.Rates.Where(r => r.Option == option && r.PartId == null && r.From <= date).MaxBy(r => r.From)!.Percent;

    private static decimal SchemeOwed(string methodId, string option, DateTime periodStart, params (string Code, decimal Amount, DateTime Date)[] sales)
    {
        SalesTaxRulesService rules = SalesTaxTestRules.Service("JP");
        TaxRegistration reg = SalesTaxSchemesTests.Registration("JP", "jp-nta", methodId, option);
        reg.Frequency = SalesTaxFrequency.Yearly;
        CompanyData data = SalesTaxSchemesTests.Company("Japan", null, "JPY", reg);
        foreach ((string code, decimal amount, DateTime date) in sales)
        {
            SalesTaxSchemesTests.Sale(data, rules, code, amount, date, "JPY");
        }

        var year = new SalesTaxPeriods.Period(periodStart, periodStart.AddYears(1).AddDays(-1), null);
        return SalesTaxReturns.For(data, reg, year, rules: rules).Owed;
    }

    private static readonly DateTime May2027 = new(2027, 5, 15);

    [Fact(DisplayName = "JP simplified tax, leaflet p.2 example: retail, food 20,000,000 yen (tax 200,000 at 1%) and sundries 3,000,000 yen (tax 300,000), owed 60,000")]
    public void SimplifiedTax_LeafletExample() =>
        Assert.Equal(60000m, SchemeOwed("simplified", "retail", new DateTime(2027, 1, 1),
            ("JP:food", 20000000m, May2027), ("JP:standard", 3000000m, May2027)));

    [Fact(DisplayName = "JP simplified tax, No.6505 by hand: wholesale, 1,000,000 yen at 10% is 100,000 tax, 90% deemed, 10,000 owed")]
    public void SimplifiedTax_Wholesale() =>
        Assert.Equal(10000m, SchemeOwed("simplified", "wholesale", new DateTime(2027, 1, 1), ("JP:standard", 1000000m, SaleDate)));

    [Fact(DisplayName = "JP simplified tax, No.6505 by hand: services, 500,000 yen at 10% is 50,000 tax, 50% deemed, 25,000 owed")]
    public void SimplifiedTax_Services() =>
        Assert.Equal(25000m, SchemeOwed("simplified", "services", new DateTime(2027, 1, 1), ("JP:standard", 500000m, SaleDate)));

    [Fact(DisplayName = "JP simplified tax, leaflet p.2 method by hand: food owes nothing beside 90%+ sundries; sundries 10,000,000 yen (tax 1,000,000) at retail 80% owe 200,000")]
    public void SimplifiedTax_FoodBesideMostlySundries() =>
        Assert.Equal(200000m, SchemeOwed("simplified", "retail", new DateTime(2027, 1, 1),
            ("JP:standard", 10000000m, May2027), ("JP:food", 10000000m, May2027)));

    [Fact(DisplayName = "JP simplified tax, leaflet p.2 method by hand: a grocer's 100,000,000 yen food owes nothing; sundries tax 100,000 at retail 80% owe 20,000")]
    public void SimplifiedTax_SundriesBesideMostlyFood() =>
        Assert.Equal(20000m, SchemeOwed("simplified", "retail", new DateTime(2027, 1, 1),
            ("JP:food", 100000000m, May2027), ("JP:standard", 1000000m, May2027)));

    [Fact(DisplayName = "JP simplified tax, pamphlet p.4 and No.6505 by hand: food back at 8% from 2029-04-01, 1,000,000 yen is 80,000 tax, retail 80% deemed, 16,000 owed")]
    public void SimplifiedTax_FoodAfterTheCut() =>
        Assert.Equal(16000m, SchemeOwed("simplified", "retail", new DateTime(2029, 1, 1), ("JP:food", 1000000m, new DateTime(2029, 5, 15))));

    [Fact(DisplayName = "JP simplified tax, No.6118 注3 and No.6505 by hand: retail, 1,000,000 yen sale (tax 100,000) beside a 100,000 yen reverse-charge purchase owes 20,000, as if the purchase were never made")]
    public void SimplifiedTax_ReverseChargePurchaseIsIgnored()
    {
        SalesTaxRulesService rules = SalesTaxTestRules.Service("JP");
        TaxRegistration reg = SalesTaxSchemesTests.Registration("JP", "jp-nta", "simplified", "retail");
        reg.Frequency = SalesTaxFrequency.Yearly;
        CompanyData data = SalesTaxSchemesTests.Company("Japan", null, "JPY", reg);
        SalesTaxSchemesTests.Sale(data, rules, "JP:standard", 1000000m, May2027, "JPY");
        SalesTaxSchemesTests.Purchase(data, rules, "JP:reverse-charge", 100000m, May2027, "JPY");

        var year = new SalesTaxPeriods.Period(new DateTime(2027, 1, 1), new DateTime(2027, 12, 31), null);
        Assert.Equal(20000m, SalesTaxReturns.For(data, reg, year, rules: rules).Owed);
    }

    [Fact]
    public void ReverseChargeIsClaimedUnderBothSchemes()
    {
        Assert.True(Rules.FilingMethods.Single(m => m.Id == "simplified").ClaimsReverseCharge);
        Assert.True(Rules.FilingMethods.Single(m => m.Id == "special").ClaimsReverseCharge);
    }

    [Fact(DisplayName = "JP 20% special rule, 2割特例の概要: a sole proprietor's 2026 sales tax 100,000 yen owes 20,000")]
    public void SpecialRule_SoleProprietor2026() =>
        Assert.Equal(20000m, SchemeOwed("special", "individual", new DateTime(2026, 1, 1), ("JP:standard", 1000000m, new DateTime(2026, 6, 15))));

    [Fact(DisplayName = "JP 30% special rule, 令和8年度税制改正特集: a sole proprietor's 2027 sales tax 100,000 yen owes 30,000")]
    public void SpecialRule_SoleProprietor2027() =>
        Assert.Equal(30000m, SchemeOwed("special", "individual", new DateTime(2027, 1, 1), ("JP:standard", 1000000m, new DateTime(2027, 6, 15))));

    [Fact(DisplayName = "JP 30% special rule by hand: food at 8% on 2027-02-15, 1,000,000 yen is 80,000 tax, 30% owed is 24,000")]
    public void SpecialRule_FoodBeforeTheCut() =>
        Assert.Equal(24000m, SchemeOwed("special", "individual", new DateTime(2027, 1, 1), ("JP:food", 1000000m, SaleDate)));

    [Fact(DisplayName = "JP special rule, pamphlet p.6 and Q&A 問3-6: 1% food owes nothing; 1,000,000 yen food and 1,000,000 yen sundries (tax 100,000) owe 30,000")]
    public void SpecialRule_FoodAtOnePercent() =>
        Assert.Equal(30000m, SchemeOwed("special", "individual", new DateTime(2027, 1, 1),
            ("JP:food", 1000000m, May2027), ("JP:standard", 1000000m, May2027)));

    [Fact(DisplayName = "JP 20% special rule, 2割特例の概要: a company's 2026 sales tax 100,000 yen owes 20,000")]
    public void SpecialRule_Company2026() =>
        Assert.Equal(20000m, SchemeOwed("special", "corporation", new DateTime(2026, 1, 1), ("JP:standard", 1000000m, new DateTime(2026, 6, 15))));

    [Fact(DisplayName = "JP special rule, 令和8年度税制改正特集: the 30% rule covers 2027 and 2028 only, so 2029 sales tax 100,000 yen is owed in full")]
    public void SpecialRule_EndsAfter2028() =>
        Assert.Equal(100000m, SchemeOwed("special", "individual", new DateTime(2029, 1, 1), ("JP:standard", 1000000m, new DateTime(2029, 2, 15))));

    [Fact]
    public void SpecialRule_NoDominantShare()
    {
        FilingMethodRule method = Rules.FilingMethods.Single(m => m.Id == "special");

        Assert.Equal(FilingMethodKind.DeemedPurchaseShare, method.Kind);
        Assert.Equal(FilingMethodRule.Tax, method.Base);
        Assert.Null(method.DominantShare);
    }

    [Fact]
    public void PlaceOfSupply_HomeSale()
    {
        (CompanyData data, TaxCodeChooser chooser) = Japanese();
        string customer = AddCustomer(data, "Japan", "Tokyo");

        TaxChoice choice = chooser.ForSale(new SaleContext(SaleDate, customer, null, false));

        Assert.Equal("JP:standard", choice.CodeId);
        Assert.Equal("JP", choice.Place.Country);
        Assert.Equal("jp-nta", choice.OwedToAgencyId);
    }

    // The consumption tax is one national tax with no prefecture rates (No.6303), so a sale to another prefecture is a home sale.
    [Fact]
    public void PlaceOfSupply_OtherPrefecture()
    {
        (CompanyData data, TaxCodeChooser chooser) = Japanese();
        string customer = AddCustomer(data, "Japan", "Osaka");

        TaxChoice choice = chooser.ForSale(new SaleContext(SaleDate, customer, null, false));

        Assert.Equal("JP:standard", choice.CodeId);
        Assert.Equal("jp-nta", choice.OwedToAgencyId);
    }

    // No.6551 (1): goods exported are exempt.
    [Fact]
    public void PlaceOfSupply_ExportOfGoods()
    {
        (CompanyData data, TaxCodeChooser chooser) = Japanese();
        string customer = AddCustomer(data, "United States");

        Assert.Equal("JP:export", chooser.ForSale(new SaleContext(SaleDate, customer, null, false)).CodeId);
    }

    // No.6551 (4): services to a non-resident are exempt, whether the customer is a business or a consumer.
    [Fact]
    public void PlaceOfSupply_ServicesAbroad()
    {
        (CompanyData data, TaxCodeChooser chooser) = Japanese();
        string business = AddCustomer(data, "United States", taxNumber: "12-3456789");
        string consumer = AddCustomer(data, "United States");

        Assert.Equal("JP:export", chooser.ForSale(new SaleContext(SaleDate, business, null, true)).CodeId);
        Assert.Equal("JP:export", chooser.ForSale(new SaleContext(SaleDate, consumer, null, true)).CodeId);
    }

    [Fact]
    public void PlaceOfSupplyRules()
    {
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Services);
    }

    // No.6501: a business owes the tax when its taxable sales two years earlier, or in the first half of last year, passed 10,000,000 yen.
    [Fact]
    public void Threshold()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal("jp-nta", threshold.AgencyId);
        Assert.Equal(10000000m, threshold.Amount);
        Assert.Equal("JPY", threshold.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
    }

    [Fact]
    public void Country()
    {
        Assert.Null(Rules.MemberOf);
        Assert.Equal("JPY", Rules.Currency);
        // No.6902: prices shown to consumers must include the tax.
        Assert.True(Rules.PricesIncludeTax);
        Assert.Equal(new DateTime(2026, 12, 25), Rules.CheckedOn);
        // The 30% special rule starts with 2027 periods, the first change after the check.
        Assert.Equal(new DateTime(2027, 1, 1), Rules.ReviewBy);
        Assert.NotEmpty(Rules.Sources);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
