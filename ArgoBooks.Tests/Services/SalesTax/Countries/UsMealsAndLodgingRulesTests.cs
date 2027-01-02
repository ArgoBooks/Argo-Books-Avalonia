using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

// Meals and lodging rates in Maine, Vermont, Connecticut and New Hampshire, and the Hawaii pass-on rates. Every expected value is read from the official pages saved under Sales tax sources\US\{ST}\.
public class UsMealsAndLodgingRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 3, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("US");

    private static decimal? Percent(string partId, DateTime date) => Rules.Part(partId)!.PercentOn(date);

    private static decimal CodePercent(string codeId, DateTime date) =>
        Rules.Code(codeId)!.Parts.Sum(p => Percent(p.PartId, date) ?? 0m);

    private static decimal Tax(string codeId, decimal amount, DateTime date) =>
        Math.Round(amount * CodePercent(codeId, date) / 100m, 2, MidpointRounding.AwayFromZero);

    private static string Name(string codeId, DateTime date) =>
        new TaxCodeCatalog(new CompanyData(), SalesTaxTestRules.Service("US")).Resolve("US:" + codeId, date)!.Name;

    private static void AssertKindCode(string codeId, string region, string kind, TaxTreatment treatment, params string[] partIds)
    {
        TaxCodeRule code = Rules.Code(codeId)!;
        Assert.Equal(region, code.Region);
        Assert.Equal(kind, code.ProductKind);
        Assert.Equal(treatment, code.Treatment);
        Assert.False(code.IsDefault);
        Assert.Equal(partIds, code.Parts.Select(p => p.PartId));
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }

    [Fact(DisplayName = "ME: prepared food and liquor in licensed establishments 8% from 2013-10-01, lodging 8% then 9% from 2016-01-01 (36 MRS 1811(1)(A) and (B); MRS Rates & Due Dates table)")]
    public void Maine_PreparedFoodAndLodging()
    {
        AssertKindCode("me-restaurant-meals", "ME", "restaurantMeals", TaxTreatment.Standard, "us-me-prepared-food");
        AssertKindCode("me-alcohol", "ME", "alcohol", TaxTreatment.Standard, "us-me-prepared-food");
        AssertKindCode("me-accommodation", "ME", "accommodation", TaxTreatment.Standard, "us-me-lodging");

        Assert.Null(Percent("us-me-prepared-food", new DateTime(2013, 9, 30)));
        Assert.Equal(8m, Percent("us-me-prepared-food", new DateTime(2013, 10, 1)));
        Assert.Equal(8.00m, Tax("me-restaurant-meals", 100.00m, SaleDate));

        Assert.Equal(8m, Percent("us-me-lodging", new DateTime(2015, 12, 31)));
        Assert.Equal(9m, Percent("us-me-lodging", new DateTime(2016, 1, 1)));
        Assert.Equal(13.50m, Tax("me-accommodation", 150.00m, SaleDate));
        Assert.Equal("Maine lodging 9%", Name("me-accommodation", SaleDate));
    }

    [Fact(DisplayName = "ME: grocery staples and medicines sold on prescription are exempt (36 MRS 1760(3) and (5))")]
    public void Maine_GroceriesAndMedicineExempt()
    {
        AssertKindCode("me-groceries", "ME", "groceries", TaxTreatment.Exempt);
        AssertKindCode("me-medicine", "ME", "medicine", TaxTreatment.Exempt);
    }

    [Fact(DisplayName = "VT: meals and rooms 9% since 1997-10-01, alcoholic beverages served 10% since 1989-06-01 (32 V.S.A. 9241; Department of Taxes 9% and 10% tax schedules)")]
    public void Vermont_MealsRoomsAndAlcohol()
    {
        AssertKindCode("vt-restaurant-meals", "VT", "restaurantMeals", TaxTreatment.Standard, "us-vt-meals");
        AssertKindCode("vt-alcohol", "VT", "alcohol", TaxTreatment.Standard, "us-vt-alcohol");
        AssertKindCode("vt-accommodation", "VT", "accommodation", TaxTreatment.Standard, "us-vt-rooms");

        Assert.Null(Percent("us-vt-meals", new DateTime(1997, 9, 30)));
        Assert.Equal(9m, Percent("us-vt-meals", new DateTime(1997, 10, 1)));
        Assert.Equal(9m, Percent("us-vt-rooms", new DateTime(1997, 10, 1)));
        Assert.Null(Percent("us-vt-alcohol", new DateTime(1989, 5, 31)));
        Assert.Equal(10m, Percent("us-vt-alcohol", new DateTime(1989, 6, 1)));

        Assert.Equal(9.00m, Tax("vt-restaurant-meals", 100.00m, SaleDate));
        Assert.Equal(10.00m, Tax("vt-alcohol", 100.00m, SaleDate));
        Assert.Equal(18.00m, Tax("vt-accommodation", 200.00m, SaleDate));
    }

    [Fact(DisplayName = "VT: drugs, food for off-premises consumption and clothing are exempt (32 V.S.A. 9741(2), (13) and (45))")]
    public void Vermont_GroceriesMedicineAndClothingExempt()
    {
        AssertKindCode("vt-groceries", "VT", "groceries", TaxTreatment.Exempt);
        AssertKindCode("vt-medicine", "VT", "medicine", TaxTreatment.Exempt);
        AssertKindCode("vt-clothing", "VT", "clothing", TaxTreatment.Exempt);
        AssertKindCode("vt-childrens-clothing", "VT", "childrensClothing", TaxTreatment.Exempt);
    }

    [Fact(DisplayName = "CT: meals 6.35% plus 1% = 7.35% from 2019-10-01, hotel rooms 15% from 2011-07-01 (C.G.S. 12-408(1)(A), (B) and (I), P.A. 19-117 and 11-6; DRS rate table)")]
    public void Connecticut_MealsAndHotelRooms()
    {
        AssertKindCode("ct-restaurant-meals", "CT", "restaurantMeals", TaxTreatment.Standard, "us-ct-state", "us-ct-meals");
        AssertKindCode("ct-accommodation", "CT", "accommodation", TaxTreatment.Standard, "us-ct-room-occupancy");

        Assert.Equal(6.35m, CodePercent("ct-restaurant-meals", new DateTime(2019, 9, 30)));
        Assert.Equal(7.35m, CodePercent("ct-restaurant-meals", new DateTime(2019, 10, 1)));
        Assert.Equal(7.35m, Tax("ct-restaurant-meals", 100.00m, SaleDate));
        Assert.Equal("Connecticut meals 7.35%", Name("ct-restaurant-meals", SaleDate));

        Assert.Null(Percent("us-ct-room-occupancy", new DateTime(2011, 6, 30)));
        Assert.Equal(15m, Percent("us-ct-room-occupancy", new DateTime(2011, 7, 1)));
        Assert.Equal(30.00m, Tax("ct-accommodation", 200.00m, SaleDate));
    }

    [Fact(DisplayName = "CT: prescription medicine and food products are exempt (C.G.S. 12-412(4) and (13))")]
    public void Connecticut_GroceriesAndMedicineExempt()
    {
        AssertKindCode("ct-groceries", "CT", "groceries", TaxTreatment.Exempt);
        AssertKindCode("ct-medicine", "CT", "medicine", TaxTreatment.Exempt);
    }

    [Fact(DisplayName = "NH: meals and rooms 9% from 2009-07-01 (Laws 2009, 144:4) and 8.5% for periods from 2021-10-01 (NH DRA Meals & Rooms page; RSA 78-A:6)")]
    public void NewHampshire_MealsAndRooms()
    {
        AssertKindCode("nh-restaurant-meals", "NH", "restaurantMeals", TaxTreatment.Standard, "us-nh-meals-rooms");
        AssertKindCode("nh-accommodation", "NH", "accommodation", TaxTreatment.Standard, "us-nh-meals-rooms");
        Assert.DoesNotContain(Rules.Codes, c => c.Region == "NH" && c.IsDefault);

        Assert.Null(Percent("us-nh-meals-rooms", new DateTime(2009, 6, 30)));
        Assert.Equal(9m, Percent("us-nh-meals-rooms", new DateTime(2009, 7, 1)));
        Assert.Equal(9m, Percent("us-nh-meals-rooms", new DateTime(2021, 9, 30)));
        Assert.Equal(8.5m, Percent("us-nh-meals-rooms", new DateTime(2021, 10, 1)));
        Assert.Equal(8.50m, Tax("nh-restaurant-meals", 100.00m, SaleDate));
        Assert.Equal("New Hampshire meals 8.5%", Name("nh-restaurant-meals", SaleDate));
    }

    [Fact(DisplayName = "NH: the Department of Revenue Administration takes a monthly return due the 15th of the next month, so January 2027 is due 2027-02-15 (RSA 78-A:8)")]
    public void NewHampshire_MonthlyReturnDueThe15th()
    {
        TaxAgencyRule agency = Rules.Agency("us-nh")!;
        Assert.Equal("NH", agency.Region);
        Assert.Equal("USD", agency.Currency);
        Assert.Equal([SalesTaxFrequency.Monthly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Monthly, agency.DefaultFrequency);
        Assert.Equal(new DateTime(2027, 2, 15), SalesTaxDueDates.For(Rules, "us-nh", new DateTime(2027, 1, 31), SalesTaxFrequency.Monthly));
        Assert.DoesNotContain(Rules.Thresholds, t => t.AgencyId == "us-nh");
    }

    [Fact(DisplayName = "HI: the default code passes on GET with the 0.5% county surcharge every county levies from 2024-01-01 to 2030-12-31, 4.712%, so 1,000.00 collects 47.12; 4.1666% before Maui's surcharge and from 2031 (DOTAX county surcharge page and pass-on table Sep 2023; Tax Announcement 2023-05)")]
    public void Hawaii_DefaultCodePassesOnTheGet()
    {
        TaxCodeRule code = Rules.Code("hi")!;
        Assert.True(code.IsDefault);
        Assert.Equal(["us-hi-passon"], code.Parts.Select(p => p.PartId));
        Assert.Equal(4m, Percent("us-hi-state", SaleDate));
        Assert.Null(Percent("us-hi-passon", new DateTime(2019, 12, 31)));
        Assert.Equal(4.1666m, Percent("us-hi-passon", new DateTime(2020, 1, 1)));
        Assert.Equal(4.1666m, Percent("us-hi-passon", new DateTime(2023, 12, 31)));
        Assert.Equal(4.712m, Percent("us-hi-passon", new DateTime(2024, 1, 1)));
        Assert.Equal(4.712m, Percent("us-hi-passon", new DateTime(2030, 12, 31)));
        Assert.Equal(4.1666m, Percent("us-hi-passon", new DateTime(2031, 1, 1)));

        Assert.Equal(47.12m, Tax("hi", 1000.00m, SaleDate));
        Assert.Equal(41.67m, Tax("hi", 1000.00m, new DateTime(2031, 1, 1)));
        Assert.Equal(41.67m, Math.Round(1041.67m * 4m / 100m, 2, MidpointRounding.AwayFromZero));
        Assert.Equal("Hawaii 4.712%", Name("hi", SaleDate));
    }

    [Fact(DisplayName = "HI: county surcharge codes pass on 4.712%, so 1,000.00 collects 47.12; Hawaii County 4.4386% in 2019, Maui from 2024-01-01, all to 2030-12-31 (DOTAX pass-on table Sep 2023; Tax Announcements 2006-15, 2018-14, 2019-04, 2023-05)")]
    public void Hawaii_CountySurchargeCodes()
    {
        foreach ((string codeId, string partId) in new[] { ("hi-honolulu", "us-hi-passon-honolulu"), ("hi-kauai", "us-hi-passon-kauai"), ("hi-hawaii-county", "us-hi-passon-hawaii-county"), ("hi-maui", "us-hi-passon-maui") })
        {
            TaxCodeRule code = Rules.Code(codeId)!;
            Assert.False(code.IsDefault);
            Assert.Null(code.ProductKind);
            Assert.Equal("HI", code.Region);
            Assert.Equal([partId], code.Parts.Select(p => p.PartId));
            Assert.Equal(4.712m, Percent(partId, SaleDate));
            Assert.Equal(47.12m, Tax(codeId, 1000.00m, SaleDate));
            Assert.Equal(4.712m, Percent(partId, new DateTime(2030, 12, 31)));
            Assert.Equal(4.1666m, Percent(partId, new DateTime(2031, 1, 1)));
        }

        Assert.Equal(4.712m, Percent("us-hi-passon-honolulu", new DateTime(2007, 1, 1)));
        Assert.Null(Percent("us-hi-passon-kauai", new DateTime(2018, 12, 31)));
        Assert.Equal(4.712m, Percent("us-hi-passon-kauai", new DateTime(2019, 1, 1)));
        Assert.Equal(4.4386m, Percent("us-hi-passon-hawaii-county", new DateTime(2019, 12, 31)));
        Assert.Equal(4.712m, Percent("us-hi-passon-hawaii-county", new DateTime(2020, 1, 1)));
        Assert.Equal(4.1666m, Percent("us-hi-passon-maui", new DateTime(2023, 12, 31)));
        Assert.Equal(4.712m, Percent("us-hi-passon-maui", new DateTime(2024, 1, 1)));
        Assert.Equal("Hawaii GET with Oahu (Honolulu) surcharge 4.712%", Name("hi-honolulu", SaleDate));
    }

    [Fact(DisplayName = "HI: drugs sold to individuals by a pharmacy or practitioner are exempt from GET (HRS 237-24.3(6), DOTAX GET exemptions page)")]
    public void Hawaii_MedicineExempt()
    {
        AssertKindCode("hi-medicine", "HI", "medicine", TaxTreatment.Exempt);
    }
}
