using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class NoRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("NO");

    private static decimal Tax(string codeId, decimal amount, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"NO has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static DateTime? Due(string agencyId, SalesTaxFrequency frequency, DateTime periodEnd) =>
        SalesTaxDueDates.For(Rules, agencyId, periodEnd, frequency);

    private static decimal Share(TaxCodeRule code) =>
        code.Parts.Single().ClaimableShare ?? Rules.Part(code.Parts.Single().PartId)!.ClaimableShare;

    [Fact(DisplayName = "Standard sale at 25% (Stortingsvedtak 2027 section 2)")]
    public void StandardSale()
    {
        Assert.Equal(25.00m, Tax("standard", 100.00m, SaleDate));
        Assert.Equal(TaxTreatment.Standard, Rules.Code("standard")!.Treatment);
        Assert.True(Rules.Code("standard")!.IsDefault);
    }

    [Fact(DisplayName = "Food at 15% (Stortingsvedtak 2027 section 3, mval 5-2)")]
    public void FoodSale()
    {
        TaxCodeRule food = Rules.Code("food")!;

        Assert.Equal("groceries", food.ProductKind);
        Assert.Equal(30.00m, Tax("food", 200.00m, SaleDate));
    }

    [Fact(DisplayName = "Food served as a restaurant service stays at 25% (mval 5-2 (1) second sentence)")]
    public void ServedFoodIsStandard()
    {
        Assert.DoesNotContain(Rules.Codes, c => c.ProductKind == "restaurantMeals");
        Assert.Equal(25.00m, Tax("standard", 100.00m, SaleDate));
    }

    [Fact(DisplayName = "Alcohol is not food and stays at 25% (mval 5-2 (3))")]
    public void AlcoholIsStandard()
    {
        Assert.DoesNotContain(Rules.Codes, c => c.ProductKind == "alcohol");
    }

    [Theory(DisplayName = "12% services: transport, accommodation, cinema and the rest (Stortingsvedtak 2027 section 4)")]
    [InlineData("passenger-transport", "passengerTransport")]
    [InlineData("accommodation", "accommodation")]
    [InlineData("reduced-12", null)]
    public void TwelvePercentServices(string codeId, string? kind)
    {
        Assert.Equal(kind, Rules.Code(codeId)!.ProductKind);
        Assert.Equal(12.00m, Tax(codeId, 100.00m, SaleDate));
    }

    [Fact(DisplayName = "Fish sold through a sales organisation at 11.11% (Stortingsvedtak 2027 section 5)")]
    public void FishSale()
    {
        Assert.Equal(11.11m, Tax("fish", 100.00m, SaleDate));
        Assert.Equal(111.10m, Tax("fish", 1000.00m, SaleDate));
    }

    [Fact(DisplayName = "Water and wastewater go from 25% to 15% on 2025-07-01 (Skatteetaten water rates page)")]
    public void WaterRateChange()
    {
        Assert.Equal(25.00m, Tax("water", 100.00m, new DateTime(2025, 6, 30)));
        Assert.Equal(15.00m, Tax("water", 100.00m, new DateTime(2025, 7, 1)));
        Assert.Equal(15.00m, Tax("water", 100.00m, SaleDate));
    }

    [Theory(DisplayName = "Rates reach back to the year each started (Skatteetaten rate tables for 2007, 2012, 2017 and 2018)")]
    [InlineData("standard", 2007, 25)]
    [InlineData("food", 2012, 15)]
    [InlineData("reduced-12", 2018, 12)]
    public void RatesReachBackToTheirStart(string code, int year, int percent)
    {
        Assert.Equal((decimal)percent, Tax(code, 100.00m, new DateTime(year, 1, 1)));
        Assert.Equal((decimal)percent, Tax(code, 100.00m, new DateTime(2024, 12, 31)));
    }

    [Fact(DisplayName = "The other rates are the same in 2025, 2026 and 2027 (the three Stortingsvedtak)")]
    public void RatesDoNotChangeAtNewYear()
    {
        foreach (string code in new[] { "standard", "food", "reduced-12", "fish" })
        {
            Assert.Equal(Tax(code, 100.00m, new DateTime(2026, 12, 31)), Tax(code, 100.00m, new DateTime(2027, 1, 1)));
            Assert.Equal(Tax(code, 100.00m, new DateTime(2025, 1, 1)), Tax(code, 100.00m, new DateTime(2027, 1, 1)));
        }
    }

    [Theory(DisplayName = "Books and newspapers are zero-rated (mval 6-4, 6-1)")]
    [InlineData("books", "books")]
    [InlineData("newspapers", "newspapers")]
    public void ZeroRatedProducts(string codeId, string kind)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.Equal(kind, code.ProductKind);
        Assert.Empty(code.Parts);
    }

    [Theory(DisplayName = "Exempt supplies: finance, insurance, teaching, health, rent, land (mval 3-2, 3-5, 3-6, 3-11)")]
    [InlineData("financialServices")]
    [InlineData("insurance")]
    [InlineData("education")]
    [InlineData("healthcare")]
    [InlineData("residentialRent")]
    [InlineData("land")]
    public void ExemptProducts(string kind)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == kind);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
    }

    [Fact(DisplayName = "Generic zero-rated and exempt codes exist (Skatteetaten fritak og unntak page)")]
    public void ZeroAndExemptCodes()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("exempt")!.Treatment);
        Assert.Equal(TaxTreatment.OutOfScope, Rules.Code("none")!.Treatment);
    }

    [Theory(DisplayName = "No deduction for serving, representation, gifts or passenger cars (mval 8-3 (1) a, e, f; 8-4)")]
    [InlineData("meals-no", "meals")]
    [InlineData("entertainment-no", "entertainment")]
    [InlineData("gifts-no", "gifts")]
    [InlineData("vehicles-no", "vehicles")]
    public void NonClaimablePurchases(string codeId, string kind)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(kind, code.PurchaseKind);
        Assert.False(code.ForSales);
        Assert.Equal("no-mva-25", Assert.Single(code.Parts).PartId);
        Assert.Equal(0m, Share(code));
    }

    [Fact(DisplayName = "An ordinary purchase claims all of its 25% (mval 8-1)")]
    public void OrdinaryPurchaseClaimsAll()
    {
        Assert.Equal(1m, Share(Rules.Code("standard")!));
    }

    [Fact(DisplayName = "Skatteetaten fradrag page: an invoice of 125 000 including VAT holds 25 000 of VAT")]
    public void VatInsideAGrossPrice()
    {
        decimal percent = Rules.Part("no-mva-25")!.PercentOn(SaleDate)!.Value;

        Assert.Equal(25000m, Math.Round(125000m * percent / (100m + percent), 2, MidpointRounding.AwayFromZero));
    }

    [Fact(DisplayName = "Remote services bought from abroad carry reverse-charge VAT at 25% (mval 3-30, 11-3)")]
    public void ReverseChargePurchase()
    {
        TaxCodeRule code = Rules.Code("reverse-charge-purchase")!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(250.00m, Tax("reverse-charge-purchase", 1000.00m, SaleDate));
        Assert.Equal("reverse-charge-purchase", Rules.PlaceOfSupply.ImportedServicesCode);
    }

    [Fact(DisplayName = "Home sale, export and remote services abroad are placed by the customer (mval 6-21, 6-22)")]
    public void PlaceOfSupply()
    {
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Services);

        TaxCodeRule export = Rules.Code(Rules.PlaceOfSupply.ExportCode)!;
        Assert.Equal(TaxTreatment.ZeroRated, export.Treatment);
        Assert.False(export.ForPurchases);

        TaxCodeRule abroad = Rules.Code(Rules.PlaceOfSupply.BusinessServicesAbroadCode!)!;
        Assert.Equal(TaxTreatment.ZeroRated, abroad.Treatment);
        Assert.False(string.IsNullOrWhiteSpace(abroad.InvoiceNote));
    }

    [Fact(DisplayName = "Foreign sellers: VOEC for consumers, buyer reverse charge for businesses (Skatteetaten VOEC page)")]
    public void ForeignSellers()
    {
        ForeignSellerRule sellers = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.Owed, sellers.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.Owed, sellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, sellers.ServicesToBusinesses);
    }

    [Fact(DisplayName = "No flat-rate scheme or cash basis: only the regular method (mval 15-9)")]
    public void OnlyRegularMethod()
    {
        FilingMethodRule method = Assert.Single(Rules.FilingMethods);

        Assert.Equal(FilingMethodKind.Regular, method.Kind);
        Assert.False(method.CashBasisAllowed);
    }

    [Fact(DisplayName = "Consumer prices include VAT (prisopplysning for varer, section 2 a)")]
    public void PricesIncludeTax()
    {
        Assert.True(Rules.PricesIncludeTax);
        Assert.Equal("NOK", Rules.Currency);
    }

    [Fact(DisplayName = "Filing every second month is the default; low turnover may file yearly (Skatteetaten betale mva)")]
    public void Frequencies()
    {
        TaxAgencyRule agency = Rules.Agency("no-skatteetaten")!;

        Assert.Equal(SalesTaxFrequency.TwoMonthly, agency.DefaultFrequency);
        Assert.Equal([SalesTaxFrequency.TwoMonthly, SalesTaxFrequency.Yearly], agency.Frequencies);
        Assert.Equal([SalesTaxFrequency.Quarterly], Rules.Agency("no-voec")!.Frequencies);
    }

    [Theory(DisplayName = "Two-monthly returns are due one month and ten days after the period (skatteforvaltningsforskriften 8-3-10 (1))")]
    [InlineData(2026, 12, 31, 2027, 2, 10)]
    [InlineData(2027, 4, 30, 2027, 6, 10)]
    [InlineData(2027, 10, 31, 2027, 12, 10)]
    public void TwoMonthlyDueDates(int year, int month, int day, int dueYear, int dueMonth, int dueDay)
    {
        Assert.Equal(new DateTime(dueYear, dueMonth, dueDay), Due("no-skatteetaten", SalesTaxFrequency.TwoMonthly, new DateTime(year, month, day)));
    }

    [Fact(DisplayName = "The May to June period is due on 31 August (skatteforvaltningsforskriften 8-3-10 (1) second sentence)")]
    public void ThirdPeriodDueAugust31()
    {
        Assert.Equal(new DateTime(2027, 8, 31), Due("no-skatteetaten", SalesTaxFrequency.TwoMonthly, new DateTime(2027, 6, 30)));
    }

    [Fact(DisplayName = "A yearly return for 2026 is due on 10 March 2027 (8-3-10 (2); Skatteetaten registrere page)")]
    public void YearlyDueDate()
    {
        Assert.Equal(new DateTime(2027, 3, 10), Due("no-skatteetaten", SalesTaxFrequency.Yearly, new DateTime(2026, 12, 31)));
    }

    [Theory(DisplayName = "VOEC returns are due on the 20th after each quarter (Skatteetaten VOEC mva-melding page)")]
    [InlineData(2026, 12, 31, 2027, 1, 20)]
    [InlineData(2027, 3, 31, 2027, 4, 20)]
    [InlineData(2027, 6, 30, 2027, 7, 20)]
    [InlineData(2027, 9, 30, 2027, 10, 20)]
    public void VoecDueDates(int year, int month, int day, int dueYear, int dueMonth, int dueDay)
    {
        Assert.Equal(new DateTime(dueYear, dueMonth, dueDay), Due("no-voec", SalesTaxFrequency.Quarterly, new DateTime(year, month, day)));
    }

    [Fact(DisplayName = "Both registers start at NOK 50 000 in 12 months (Skatteetaten registrere and VOEC registrere pages)")]
    public void Thresholds()
    {
        Assert.Equal(2, Rules.Thresholds.Count);
        foreach (string agency in new[] { "no-skatteetaten", "no-voec" })
        {
            ThresholdRule threshold = Rules.Thresholds.Single(t => t.AgencyId == agency);
            Assert.Equal(50000m, threshold.Amount);
            Assert.Equal("NOK", threshold.Currency);
            Assert.Equal(ThresholdRule.Previous12Months, threshold.Basis);
            Assert.Contains("50,000", threshold.Text);
        }
    }

    private static string NumberLine(string country, string agencyId, string number, string? businessType = null)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = country;
        data.Settings.Company.BusinessType = businessType;
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "home", Country = SalesTaxRegistrations.CountryOf(agencyId)!, AgencyId = agencyId, IsHome = true, Number = number });
        return Assert.Single(SalesTaxRegistrations.NumberLines(data, SalesTaxTestRules.Service(SalesTaxRegistrations.CountryOf(agencyId)!)));
    }

    [Theory(DisplayName = "Invoices print the organisation number followed by MVA, with Foretaksregisteret for an AS (bokføringsforskriften § 5-1-2)")]
    [InlineData(null, "123456789", "Org.nr. 123456789 MVA")]
    [InlineData(CompanyInfo.SoleProprietorship, "123456789", "Org.nr. 123456789 MVA")]
    [InlineData(CompanyInfo.Corporation, "123456789", "Foretaksregisteret, org.nr. 123456789 MVA")]
    [InlineData(CompanyInfo.LimitedCompany, "123456789", "Foretaksregisteret, org.nr. 123456789 MVA")]
    [InlineData(null, "123 456 789 MVA", "Org.nr. 123 456 789 MVA")]
    public void NumberLine_OrgNrMva(string? businessType, string number, string expected)
    {
        Assert.Equal(expected, NumberLine("Norway", "no-skatteetaten", number, businessType));
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
