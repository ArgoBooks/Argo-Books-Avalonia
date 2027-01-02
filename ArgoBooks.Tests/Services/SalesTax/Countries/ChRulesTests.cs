using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class ChRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("CH");

    private static decimal Tax(string partId, decimal amount, DateTime date) =>
        Math.Round(amount * Rules.Part(partId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero);

    private static decimal Saldo(decimal grossSales, string percent)
    {
        SchemeRateRule rate = Rules.FilingMethods.Single(m => m.Id == "saldo").Rates
            .Single(r => r.Percent == decimal.Parse(percent, CultureInfo.InvariantCulture));
        return Math.Round(grossSales * rate.Percent / 100m, 2, MidpointRounding.AwayFromZero);
    }

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("ch-estv")!.Due.Single(d => d.Frequency == frequency);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        DateTime monthEnd = month.AddMonths(1).AddDays(-1);
        return rule.Rule switch
        {
            DueRule.EndOfMonth => monthEnd.AddDays(rule.Days ?? 0),
            DueRule.DayOfMonth => month.AddDays(Math.Min(rule.Day!.Value, monthEnd.Day) - 1),
            _ => periodEnd.AddDays(rule.Days ?? 0),
        };
    }

    // ESTV Grundsaetze der Mehrwertsteuer (Jan 2025), 5.4.1: the normal rate has been 8.1% since 1 January 2024.
    [Fact]
    public void StandardSale_8_1Percent()
    {
        TaxCodeRule code = Rules.Code("standard")!;

        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal("ch-vat", part.PartId);
        Assert.Equal(8.10m, Tax("ch-vat", 100.00m, new DateTime(2027, 2, 15)));
        Assert.Equal("ch-estv", Rules.Part("ch-vat")!.AgencyId);
        Assert.True(code.IsDefault);
    }

    // Grundsaetze 5.4.2: the reduced rate has been 2.6% since 2024.
    [Fact]
    public void ReducedSale_2_6Percent()
    {
        Assert.Equal(2.60m, Tax("ch-vat-reduced", 100.00m, new DateTime(2027, 2, 15)));
        Assert.Equal(TaxTreatment.Reduced, Rules.Code("reduced")!.Treatment);
    }

    // Grundsaetze 5.4.3: the accommodation rate has been 3.8% since 2024.
    [Fact]
    public void AccommodationSale_3_8Percent()
    {
        Assert.Equal(3.80m, Tax("ch-vat-accommodation", 100.00m, new DateTime(2027, 2, 15)));
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == "accommodation");
        Assert.Equal("ch-vat-accommodation", Assert.Single(code.Parts).PartId);
    }

    // Grundsaetze 5.4.2 lists foodstuffs, books and newspapers, and medicines at the reduced rate.
    [Theory]
    [InlineData("groceries")]
    [InlineData("books")]
    [InlineData("newspapers")]
    [InlineData("medicine")]
    public void ReducedRateProductKinds(string kind)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == kind);

        Assert.Equal("ch-vat-reduced", Assert.Single(code.Parts).PartId);
    }

    // Grundsaetze 5.4.2: restaurant food is a hospitality supply at the normal rate, and 5.4.1 makes the normal rate the default.
    [Fact]
    public void RestaurantMealsAreNotReduced()
    {
        Assert.DoesNotContain(Rules.Codes, c => c.ProductKind == "restaurantMeals" && c.Parts.Any(p => p.PartId == "ch-vat-reduced"));
    }

    // Grundsaetze 1: 8.1 from 2024, 7.7 from 2018 to 2023, 8.0 until 2017 (3.8 / 3.7 / 3.8 for accommodation, 2.5 / 2.6 reduced).
    [Fact]
    public void RateChange_2024()
    {
        var before = new DateTime(2023, 12, 31);
        var day = new DateTime(2024, 1, 1);

        Assert.Equal(7.70m, Tax("ch-vat", 100.00m, before));
        Assert.Equal(8.10m, Tax("ch-vat", 100.00m, day));
        Assert.Equal(2.50m, Tax("ch-vat-reduced", 100.00m, before));
        Assert.Equal(2.60m, Tax("ch-vat-reduced", 100.00m, day));
        Assert.Equal(3.70m, Tax("ch-vat-accommodation", 100.00m, before));
        Assert.Equal(3.80m, Tax("ch-vat-accommodation", 100.00m, day));
    }

    [Fact]
    public void RateChange_2018()
    {
        Assert.Equal(8.00m, Tax("ch-vat", 100.00m, new DateTime(2017, 12, 31)));
        Assert.Equal(7.70m, Tax("ch-vat", 100.00m, new DateTime(2018, 1, 1)));
        Assert.Equal(3.80m, Tax("ch-vat-accommodation", 100.00m, new DateTime(2017, 12, 31)));
        Assert.Equal(3.70m, Tax("ch-vat-accommodation", 100.00m, new DateTime(2018, 1, 1)));
    }

    // The 2028 increase was rejected on 29 November 2026 (44.8% yes), so the rates stay as they are.
    [Fact]
    public void NoRateChangeAfter2024()
    {
        Assert.All(Rules.Parts, p => Assert.Equal(p.PercentOn(new DateTime(2024, 1, 1)), p.PercentOn(new DateTime(2030, 1, 1))));
    }

    // Grundsaetze 5.5 and 5.5.4: input tax on business purchases is claimed in full.
    [Fact]
    public void PurchasesAreFullyClaimable()
    {
        Assert.Equal(1m, Rules.Part("ch-vat")!.ClaimableShare);
        Assert.DoesNotContain(Rules.Codes, c => c.Treatment == TaxTreatment.PartlyClaimable);
    }

    // Grundsaetze 5.4.1 and Art. 21 and 23: exempt and zero-rated codes carry no tax.
    [Fact]
    public void ExemptAndZeroRatedCodes()
    {
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("exempt")!.Treatment);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("export")!.Treatment);
        Assert.Equal(TaxTreatment.OutOfScope, Rules.Code("none")!.Treatment);
        Assert.Empty(Rules.Code("export")!.Parts);
    }

    // Grundsaetze 4.1: healthcare, education, banks and insurance, and the sale and letting of property are exempt.
    [Theory]
    [InlineData("healthcare")]
    [InlineData("education")]
    [InlineData("financialServices")]
    [InlineData("insurance")]
    [InlineData("land")]
    [InlineData("residentialRent")]
    public void ExemptProductKinds(string kind)
    {
        Assert.Equal(TaxTreatment.Exempt, Rules.Codes.Single(c => c.ProductKind == kind).Treatment);
    }

    // Grundsaetze 5.1.4 and 8: goods shipped abroad are exempt with input tax claimed, and services go to the recipient's place.
    [Fact]
    public void PlaceOfSupply()
    {
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;

        Assert.Equal(PlaceOfSupplyRule.Customer, place.Goods);
        Assert.Equal(PlaceOfSupplyRule.Customer, place.Services);
        Assert.Equal("export", place.ExportCode);
        Assert.Equal("services-abroad", place.BusinessServicesAbroadCode);
        Assert.Equal(TaxTreatment.OutOfScope, Rules.Code("services-abroad")!.Treatment);
    }

    // ESTV Steuerpflicht Bezugsteuer: advisers' and data processing services bought from a foreign business owe the tax at the statutory rate.
    [Fact]
    public void ReverseCharge_ServicesFromAbroad()
    {
        Assert.Equal("reverse-charge-purchase", Rules.PlaceOfSupply.ImportedServicesCode);
        TaxCodeRule code = Rules.Code("reverse-charge-purchase")!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.Equal("ch-vat", Assert.Single(code.Parts).PartId);
        Assert.False(code.ForSales);
        Assert.Equal(8.10m, Tax("ch-vat", 100.00m, new DateTime(2027, 3, 1)));
    }

    // Grundsaetze 6.1.1 and 5.1.2: electronic services to consumers make a foreign seller liable, services to a business are reverse charged.
    [Fact]
    public void ForeignSellers()
    {
        ForeignSellerRule sellers = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.Owed, sellers.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, sellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, sellers.ServicesToBusinesses);
    }

    // ESTV Saldosteuersaetze und Pauschalsteuersaetze: the tax is the gross sales (tax included) times the approved rate.
    [Fact]
    public void NetTaxRateMethod_Shape()
    {
        FilingMethodRule saldo = Rules.FilingMethods.Single(m => m.Id == "saldo");

        Assert.Equal(FilingMethodKind.PercentOfSales, saldo.Kind);
        Assert.Equal(FilingMethodRule.TaxIncluded, saldo.Base);
        Assert.False(saldo.ClaimsCapitalPurchases);
        Assert.False(saldo.IsDefault);
        Assert.True(Rules.FilingMethods.Single(m => m.Id == "regular").IsDefault);
    }

    // ESTV Saldosteuersaetze ab 1. Januar 2025 (PDF): the ten rates in use are 0.1, 0.6, 1.3, 2.1, 3.0, 3.7, 4.5, 5.3, 6.2 and 6.8 percent.
    [Fact]
    public void NetTaxRates_TheTenRates()
    {
        var rates = Rules.FilingMethods.Single(m => m.Id == "saldo").Rates.Select(r => r.Percent).OrderBy(p => p).ToList();

        Assert.Equal([0.1m, 0.6m, 1.3m, 2.1m, 3.0m, 3.7m, 4.5m, 5.3m, 6.2m, 6.8m], rates);
        Assert.All(Rules.FilingMethods.Single(m => m.Id == "saldo").Rates, r => Assert.Equal(new DateTime(2025, 1, 1), r.From));
    }

    // ESTV Saldosteuersaetze und Pauschalsteuersaetze, "Wie wende ich den Saldosteuersatz an": 400,000 at 6.2% owes 24,800.
    [Fact]
    public void NetTaxRate_OfficialExample_Architect400000()
    {
        Assert.Equal(24800.00m, Saldo(400000m, "6.2"));
    }

    // Grundsaetze 7.2.2 example: CHF 216,200 including 8.1% VAT at 6.2% owes CHF 13,404.40.
    [Fact]
    public void NetTaxRate_OfficialExample_Architect216200()
    {
        Assert.Equal(13404.40m, Saldo(216200m, "6.2"));
    }

    // Worked by hand from the published method: gross sales times the rate, per Grundsaetze 7.2.2.
    [Theory]
    [InlineData("85000", "2.1", "1785.00")]
    [InlineData("120000", "0.1", "120.00")]
    [InlineData("50000", "6.8", "3400.00")]
    [InlineData("33333.33", "4.5", "1500.00")]
    public void NetTaxRate_HandWorked(string sales, string percent, string expected)
    {
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture),
            Saldo(decimal.Parse(sales, CultureInfo.InvariantCulture), percent));
    }

    // ESTV Mehrwertsteuer bezahlen: a first quarter due on 31 May (the page's own example).
    [Fact]
    public void DueDates_Quarterly()
    {
        Assert.Equal(new DateTime(2027, 5, 31), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 8, 31), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2027, 11, 30), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 9, 30)));
        Assert.Equal(new DateTime(2027, 2, 28), Due(SalesTaxFrequency.Quarterly, new DateTime(2026, 12, 31)));
    }

    // The same 60 days after the end of the period apply to half-yearly, monthly and annual returns (MWSTG Art. 71 and 86).
    [Fact]
    public void DueDates_OtherFrequencies()
    {
        Assert.Equal(new DateTime(2027, 8, 31), Due(SalesTaxFrequency.HalfYearly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2027, 2, 28), Due(SalesTaxFrequency.HalfYearly, new DateTime(2026, 12, 31)));
        Assert.Equal(new DateTime(2027, 3, 31), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 2, 28), Due(SalesTaxFrequency.Yearly, new DateTime(2026, 12, 31)));
    }

    // Grundsaetze 7.1: quarterly by default, half-yearly with net tax rates, monthly on request, annual from 2025.
    [Fact]
    public void Frequencies()
    {
        TaxAgencyRule agency = Rules.Agency("ch-estv")!;

        Assert.Equal(SalesTaxFrequency.Quarterly, agency.DefaultFrequency);
        Assert.Equal(
            [SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.HalfYearly, SalesTaxFrequency.Yearly],
            agency.Frequencies);
        Assert.Equal(["regular", "saldo"], agency.FilingMethods);
    }

    // Grundsaetze 7.3: tax on collected payments is allowed on request.
    [Fact]
    public void CashBasisAllowed()
    {
        Assert.True(Rules.FilingMethods.Single(m => m.Id == "regular").CashBasisAllowed);
    }

    // Grundsaetze 5.1.3: the registration limit is CHF 100,000 of worldwide turnover.
    [Fact]
    public void Threshold_100000()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal(100000m, threshold.Amount);
        Assert.Equal("CHF", threshold.Currency);
        Assert.Equal("ch-estv", threshold.AgencyId);
    }

    // Swiss consumer prices must be the final price, so prices include tax by default (SECO FAQ PBV).
    [Fact]
    public void PricesIncludeTax()
    {
        Assert.True(Rules.PricesIncludeTax);
        Assert.Equal("CHF", Rules.Currency);
    }

    private static string NumberLine(string country, string agencyId, string number, string? businessType = null)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = country;
        data.Settings.Company.BusinessType = businessType;
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "home", Country = SalesTaxRegistrations.CountryOf(agencyId)!, AgencyId = agencyId, IsHome = true, Number = number });
        return Assert.Single(SalesTaxRegistrations.NumberLines(data, SalesTaxTestRules.Service(SalesTaxRegistrations.CountryOf(agencyId)!)));
    }

    // ESTV UID page: the VAT number is the UID followed by MWST; a number typed with MWST keeps it once.
    [Theory]
    [InlineData("CHE-123.456.789", "CHE-123.456.789 MWST")]
    [InlineData("CHE-123.456.789 MWST", "CHE-123.456.789 MWST")]
    public void NumberLine_UidMwst(string number, string expected)
    {
        Assert.Equal(expected, NumberLine("Switzerland", "ch-estv", number));
    }

    // ESTV UID page: the number is CHE followed by nine digits in three groups, with MWST, TVA or IVA after it.
    [Theory]
    [InlineData("CHE-123.456.789", false)]
    [InlineData("CHE-123.456.789 MWST", false)]
    [InlineData("che123456789 tva", false)]
    [InlineData("CHE-123.456.78", true)]
    [InlineData("123.456.789", true)]
    public void NumberFormatCheck(string number, bool looksWrong)
    {
        Assert.Equal(looksWrong, SalesTaxRegistrations.NumberLooksWrong(Rules.Agency("ch-estv"), number));
    }

    private static TaxChoice SaleTo(Address address, bool isService = false, string? taxNumber = null, params string[] files)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Switzerland";
        data.Settings.Localization.Currency = "CHF";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "home", Country = "CH", AgencyId = "ch-estv", IsHome = true });
        data.Customers.Add(new Customer { Id = "cus-1", Address = address, TaxNumber = taxNumber });
        SalesTaxRulesService rules = SalesTaxTestRules.Service(["CH", .. files]);
        return new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules).ForSale(new SaleContext(new DateTime(2027, 2, 15), "cus-1", null, isService));
    }

    // Grundsaetze 4.1.1: Liechtenstein and Buesingen am Hochrhein are Swiss VAT territory, so a sale there carries Swiss VAT rather than the export code.
    [Fact]
    public void SaleToLiechtenstein_IsTaxedAsInSwitzerland()
    {
        TaxChoice choice = SaleTo(new Address { Country = "Liechtenstein", ZipCode = "9490" });

        Assert.Equal("CH:standard", choice.CodeId);
        Assert.Equal("CH", choice.Place.Country);
        Assert.Equal("CH:standard", SaleTo(new Address { Country = "LI" }, isService: true, taxNumber: "FL-0002.123.456-7").CodeId);
    }

    [Fact]
    public void SaleToBuesingen_IsTaxedAsInSwitzerland_WhileTheRestOfGermanyIsAnExport()
    {
        Assert.Equal("CH:standard", SaleTo(new Address { Country = "Germany", ZipCode = "78266" }).CodeId);
        Assert.Equal("CH:export", SaleTo(new Address { Country = "Germany", ZipCode = "78262" }).CodeId);
        Assert.Equal("CH:export", SaleTo(new Address { Country = "Germany" }, files: "DE").CodeId);
    }

    // German VAT leaves Buesingen out of its territory too, so a German seller's goods to Buesingen are an export.
    [Fact]
    public void GermanSaleToBuesingen_IsAnExport()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Germany";
        data.Settings.Localization.Currency = "EUR";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "home", Country = "DE", AgencyId = "de-fa", IsHome = true });
        data.Customers.Add(new Customer { Id = "cus-1", Address = new Address { Country = "Germany", ZipCode = "78266" } });
        data.Customers.Add(new Customer { Id = "cus-2", Address = new Address { Country = "Germany", ZipCode = "10115" } });
        SalesTaxRulesService rules = SalesTaxTestRules.Service("CH", "DE", "EU");
        var chooser = new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules);

        Assert.Equal("DE:export", chooser.ForSale(new SaleContext(new DateTime(2027, 2, 15), "cus-1", null, false)).CodeId);
        Assert.Equal("DE:standard", chooser.ForSale(new SaleContext(new DateTime(2027, 2, 15), "cus-2", null, false)).CodeId);
    }

    [Fact]
    public void CoveredAreas()
    {
        List<CoveredArea> areas = Rules.PlaceOfSupply.CoveredAreas!;

        Assert.Contains(areas, a => a.Country == "LI" && a.PostalCodes == null);
        Assert.Contains(areas, a => a.Country == "DE" && a.PostalCodes!.SequenceEqual(["78266"]));
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
