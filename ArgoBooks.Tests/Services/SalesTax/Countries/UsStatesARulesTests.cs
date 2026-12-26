using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class UsStatesARulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("US");

    private static decimal? Percent(string partId, DateTime date) => Rules.Part(partId)!.PercentOn(date);

    private static decimal Tax(string partId, decimal amount, DateTime date) =>
        Math.Round(amount * Percent(partId, date)!.Value / 100m, 2, MidpointRounding.AwayFromZero);

    private static DateTime? Due(string agencyId, SalesTaxFrequency frequency, DateTime periodEnd) =>
        SalesTaxDueDates.For(Rules, agencyId, periodEnd, frequency);

    private static ThresholdRule Threshold(string agencyId) => Rules.Thresholds.Single(t => t.AgencyId == agencyId);

    private static TaxChoice Sale(string homeState, string agencyId, string customerState)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "United States";
        data.Settings.Company.ProvinceState = homeState;
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "reg-1", Country = "US", AgencyId = agencyId, IsHome = true });
        data.Customers.Add(new Customer { Id = "cus-1", Address = new Address { Country = "United States", State = customerState } });
        SalesTaxRulesService rules = SalesTaxTestRules.Service("US");
        var chooser = new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules);
        return chooser.ForSale(new SaleContext(new DateTime(2027, 3, 15), "cus-1", null, false));
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }

    [Theory]
    [InlineData("AL")]
    [InlineData("AR")]
    [InlineData("AZ")]
    [InlineData("CA")]
    [InlineData("CO")]
    [InlineData("CT")]
    [InlineData("DC")]
    [InlineData("FL")]
    public void EachState_HasOneAgencyAndADefaultCodeOnItsOwnPart(string state)
    {
        string st = state.ToLowerInvariant();
        TaxAgencyRule agency = Rules.Agency("us-" + st)!;
        Assert.Equal(state, agency.Region);
        Assert.Equal("USD", agency.Currency);
        Assert.False(agency.Optional);
        Assert.Equal(["regular"], agency.FilingMethods);

        TaxPartRule part = Rules.Part($"us-{st}-state")!;
        Assert.Equal(agency.Id, part.AgencyId);
        Assert.Equal(0m, part.ClaimableShare);

        TaxCodeRule code = Rules.Code(st)!;
        Assert.True(code.IsDefault);
        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.Equal(state, code.Region);
        Assert.Equal([$"us-{st}-state"], code.Parts.Select(p => p.PartId));
    }

    [Theory(DisplayName = "State rates reach back to when the saved sources date them (ALDOR food tax notice 2023, A.R.S. 42-5010 and 42-5010.01, Colorado Legislative Council rate history, D.C. Law 22-168, Florida Tax Handbook 2025)")]
    [InlineData("us-al-state", 2023, 7, 25, "4")]
    [InlineData("us-az-state", 2021, 7, 1, "5.6")]
    [InlineData("us-co-state", 2001, 1, 1, "2.9")]
    [InlineData("us-dc-state", 2018, 10, 1, "6")]
    [InlineData("us-fl-state", 1988, 1, 1, "6")]
    public void StateRates_ReachBackToTheirStart(string partId, int year, int month, int day, string percent)
    {
        decimal expected = decimal.Parse(percent, System.Globalization.CultureInfo.InvariantCulture);
        var start = new DateTime(year, month, day);

        Assert.Null(Percent(partId, start.AddDays(-1)));
        Assert.Equal(expected, Percent(partId, start));
        Assert.Equal(expected, Percent(partId, new DateTime(2026, 6, 30)));
    }

    // ---- Alabama ----

    [Fact(DisplayName = "AL: 100.00 at 4% = 4.00 and 1,234.56 = 49.38 (ALDOR Sales and Use Tax Rates page: sales tax general 4.000%)")]
    public void Alabama_StandardSale()
    {
        Assert.Equal(4.00m, Tax("us-al-state", 100.00m, new DateTime(2027, 3, 15)));
        Assert.Equal(49.38m, Tax("us-al-state", 1234.56m, new DateTime(2027, 3, 15)));
    }

    [Fact(DisplayName = "AL: food and groceries 100.00 at 2% = 2.00 (ALDOR Sales and Use Tax Rates page: sales tax food/grocery 2.000%)")]
    public void Alabama_Groceries()
    {
        TaxCodeRule code = Rules.Code("al-groceries")!;
        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal("groceries", code.ProductKind);
        Assert.Equal(["us-al-groceries"], code.Parts.Select(p => p.PartId));
        Assert.Equal(2.00m, Tax("us-al-groceries", 100.00m, new DateTime(2027, 3, 15)));
    }

    [Fact(DisplayName = "AL: food is 3% from 2023-09-01 (Act 2023-554) and 2% from 2025-09-01 (Act 2025-305); the day before each change keeps the old rate (ALDOR notices; State Sales and Use Tax Rates page)")]
    public void Alabama_FoodRateHistory()
    {
        Assert.Null(Percent("us-al-groceries", new DateTime(2023, 8, 31)));
        Assert.Equal(3m, Percent("us-al-groceries", new DateTime(2023, 9, 1)));
        Assert.Equal(3m, Percent("us-al-groceries", new DateTime(2025, 8, 31)));
        Assert.Equal(2m, Percent("us-al-groceries", new DateTime(2025, 9, 1)));
        Assert.Equal(3.00m, Tax("us-al-groceries", 100.00m, new DateTime(2024, 6, 15)));
    }

    [Fact(DisplayName = "AL: monthly, quarterly, semiannual and annual all due the 20th after the period (ALDOR Sales Tax page; Due Date Calendar examples April 20, July 20, January 20)")]
    public void Alabama_DueDates()
    {
        TaxAgencyRule agency = Rules.Agency("us-al")!;
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.HalfYearly, SalesTaxFrequency.Yearly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Monthly, agency.DefaultFrequency);

        Assert.Equal(new DateTime(2027, 2, 20), Due("us-al", SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 4, 20), Due("us-al", SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 7, 20), Due("us-al", SalesTaxFrequency.HalfYearly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2028, 1, 20), Due("us-al", SalesTaxFrequency.HalfYearly, new DateTime(2027, 12, 31)));
        Assert.Equal(new DateTime(2028, 1, 20), Due("us-al", SalesTaxFrequency.Yearly, new DateTime(2027, 12, 31)));
    }

    [Fact(DisplayName = "AL: no threshold, the ALDOR pages name $250,000 but not the period it is measured over")]
    public void Alabama_NoThreshold()
    {
        Assert.DoesNotContain(Rules.Thresholds, t => t.AgencyId == "us-al");
    }

    // ---- Alaska ----

    [Fact(DisplayName = "AK: no state agency, part or code; ARSSTC threshold $100,000 current or previous year (ARSSTC For Businesses/Sellers)")]
    public void Alaska_OnlyTheRemoteSellerThreshold()
    {
        Assert.Null(Rules.Agency("us-ak"));
        Assert.Null(Rules.Part("us-ak-state"));
        Assert.Null(Rules.Code("ak"));

        ThresholdRule threshold = Threshold("us-ak-arsstc");
        Assert.Equal("AK", threshold.Region);
        Assert.Equal(100000m, threshold.Amount);
        Assert.Equal("USD", threshold.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
        Assert.False(string.IsNullOrWhiteSpace(threshold.Text));
    }

    // ---- Arizona ----

    [Fact(DisplayName = "AZ: 100.00 at 5.6% = 5.60 (ADOR TPT Rate Table January 2027 p.1: state rate 5.6%, effective January 1, 2027)")]
    public void Arizona_StandardSale()
    {
        Assert.Equal(5.60m, Tax("us-az-state", 100.00m, new DateTime(2027, 3, 15)));
        Assert.Equal(112.00m, Tax("us-az-state", 2000.00m, new DateTime(2027, 1, 1)));
        Assert.Equal(5.6m, Percent("us-az-state", new DateTime(2026, 12, 31)));
    }

    [Fact(DisplayName = "AZ: monthly over $8,000, quarterly $2,000 to $8,000, annual under $2,000, due the 20th (A.R.S. 42-5014(A), (B); ADOR TPT Filing Frequency)")]
    public void Arizona_DueDates()
    {
        TaxAgencyRule agency = Rules.Agency("us-az")!;
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.Yearly], agency.Frequencies);

        Assert.Equal(new DateTime(2027, 2, 20), Due("us-az", SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 4, 20), Due("us-az", SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2028, 1, 20), Due("us-az", SalesTaxFrequency.Yearly, new DateTime(2027, 12, 31)));
    }

    [Fact(DisplayName = "AZ: threshold $100,000 for 2021 and beyond, previous or current calendar year (ADOR Economic Thresholds for Out of State Sellers)")]
    public void Arizona_Threshold()
    {
        ThresholdRule threshold = Threshold("us-az");
        Assert.Equal("AZ", threshold.Region);
        Assert.Equal(100000m, threshold.Amount);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
    }

    // ---- Arkansas ----

    [Fact(DisplayName = "AR: 100.00 at 6.5% = 6.50; day before 2013-07-01 has no rate, the day of has 6.5% (DFA State Sales and Use Tax Rates: 07/01/2013 6.500%)")]
    public void Arkansas_StandardSaleAndStart()
    {
        Assert.Null(Percent("us-ar-state", new DateTime(2013, 6, 30)));
        Assert.Equal(6.5m, Percent("us-ar-state", new DateTime(2013, 7, 1)));
        Assert.Equal(6.50m, Tax("us-ar-state", 100.00m, new DateTime(2027, 3, 15)));
        Assert.Equal(81.25m, Tax("us-ar-state", 1250.00m, new DateTime(2027, 3, 15)));
    }

    [Fact(DisplayName = "AR: reduced food tax 0% from 2026-01-01 (DFA State Sales and Use Tax Rates: State Reduced Food Tax 01/01/2026 0.000%)")]
    public void Arkansas_Groceries()
    {
        TaxCodeRule code = Rules.Code("ar-groceries")!;
        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal("groceries", code.ProductKind);
        Assert.Equal(0.125m, Percent("us-ar-groceries", new DateTime(2025, 12, 31)));
        Assert.Equal(0m, Percent("us-ar-groceries", new DateTime(2026, 1, 1)));
        Assert.Equal(0.00m, Tax("us-ar-groceries", 100.00m, new DateTime(2027, 3, 15)));
    }

    [Fact(DisplayName = "AR: monthly report due the 20th of the next month (DFA Due Dates 2026 table); only monthly has a sourced due date")]
    public void Arkansas_DueDates()
    {
        TaxAgencyRule agency = Rules.Agency("us-ar")!;
        Assert.Equal([SalesTaxFrequency.Monthly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Monthly, agency.DefaultFrequency);

        Assert.Equal(new DateTime(2027, 2, 20), Due("us-ar", SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2028, 1, 20), Due("us-ar", SalesTaxFrequency.Monthly, new DateTime(2027, 12, 31)));
        Assert.Null(Due("us-ar", SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
    }

    [Fact(DisplayName = "AR: threshold $100,000 (or 200 taxable transactions) in the current or previous year (DFA Remote Sellers)")]
    public void Arkansas_Threshold()
    {
        ThresholdRule threshold = Threshold("us-ar");
        Assert.Equal("AR", threshold.Region);
        Assert.Equal(100000m, threshold.Amount);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
        Assert.Contains("200", threshold.Text);
    }

    // ---- California ----

    [Fact(DisplayName = "CA: 100.00 at 7.25% = 7.25 and 1,234.56 = 89.51 (CDTFA Pub. 73 PDF p.12: statewide base rate 7.25 percent as of January 1, 2017)")]
    public void California_StandardSale()
    {
        Assert.Equal(7.25m, Tax("us-ca-state", 100.00m, new DateTime(2027, 3, 15)));
        Assert.Equal(89.51m, Tax("us-ca-state", 1234.56m, new DateTime(2027, 3, 15)));
        Assert.Null(Percent("us-ca-state", new DateTime(2016, 12, 31)));
        Assert.Equal(7.25m, Percent("us-ca-state", new DateTime(2017, 1, 1)));
    }

    [Fact(DisplayName = "CA: returns due the last day of the month after the period, a June 30 period is due July 31 (CDTFA Pub. 73 PDF p.15)")]
    public void California_DueDates()
    {
        TaxAgencyRule agency = Rules.Agency("us-ca")!;
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.Yearly], agency.Frequencies);

        Assert.Equal(new DateTime(2027, 7, 31), Due("us-ca", SalesTaxFrequency.Quarterly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2027, 2, 28), Due("us-ca", SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2028, 1, 31), Due("us-ca", SalesTaxFrequency.Yearly, new DateTime(2027, 12, 31)));
    }

    [Fact(DisplayName = "CA: threshold $500,000 in the preceding or current calendar year (CDTFA Pub. 73 PDF p.6)")]
    public void California_Threshold()
    {
        ThresholdRule threshold = Threshold("us-ca");
        Assert.Equal("CA", threshold.Region);
        Assert.Equal(500000m, threshold.Amount);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
    }

    // ---- Colorado ----

    [Fact(DisplayName = "CO: 100.00 at 2.9% = 2.90, 1,000.00 = 29.00, 33.33 = 0.97 (Colorado Sales Tax Guide May 2026 PDF p.9: state sales tax 2.9%)")]
    public void Colorado_StandardSale()
    {
        Assert.Equal(2.90m, Tax("us-co-state", 100.00m, new DateTime(2027, 3, 15)));
        Assert.Equal(29.00m, Tax("us-co-state", 1000.00m, new DateTime(2027, 3, 15)));
        Assert.Equal(0.97m, Tax("us-co-state", 33.33m, new DateTime(2027, 3, 15)));
    }

    [Fact(DisplayName = "CO: every frequency due the 20th after the period; June return July 20, third quarter October 20 (Colorado Sales Tax Guide May 2026 PDF p.20)")]
    public void Colorado_DueDates()
    {
        TaxAgencyRule agency = Rules.Agency("us-co")!;
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.Yearly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Monthly, agency.DefaultFrequency);

        Assert.Equal(new DateTime(2027, 7, 20), Due("us-co", SalesTaxFrequency.Monthly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2027, 10, 20), Due("us-co", SalesTaxFrequency.Quarterly, new DateTime(2027, 9, 30)));
        Assert.Equal(new DateTime(2028, 1, 20), Due("us-co", SalesTaxFrequency.Yearly, new DateTime(2027, 12, 31)));
    }

    [Fact(DisplayName = "CO: threshold $100,000 in the current or previous calendar year (Colorado Sales Tax Guide May 2026 PDF p.12)")]
    public void Colorado_Threshold()
    {
        ThresholdRule threshold = Threshold("us-co");
        Assert.Equal("CO", threshold.Region);
        Assert.Equal(100000m, threshold.Amount);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
    }

    // ---- Connecticut ----

    [Fact(DisplayName = "CT: 100.00 at 6.35% = 6.35 and 59.99 = 3.81; the day before 2011-07-01 has no rate (Conn. Gen. Stat. 12-408 history, P.A. 11-6; DRS Sales and Use Tax page)")]
    public void Connecticut_StandardSaleAndStart()
    {
        Assert.Null(Percent("us-ct-state", new DateTime(2011, 6, 30)));
        Assert.Equal(6.35m, Percent("us-ct-state", new DateTime(2011, 7, 1)));
        Assert.Equal(6.35m, Tax("us-ct-state", 100.00m, new DateTime(2027, 3, 15)));
        Assert.Equal(3.81m, Tax("us-ct-state", 59.99m, new DateTime(2027, 3, 15)));
    }

    [Fact(DisplayName = "CT: due the last day of the month after the period for monthly, quarterly and annual (DRS Sales and Use Tax page; Conn. Gen. Stat. 12-414)")]
    public void Connecticut_DueDates()
    {
        TaxAgencyRule agency = Rules.Agency("us-ct")!;
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.Yearly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Monthly, agency.DefaultFrequency);

        Assert.Equal(new DateTime(2027, 2, 28), Due("us-ct", SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 4, 30), Due("us-ct", SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2028, 1, 31), Due("us-ct", SalesTaxFrequency.Yearly, new DateTime(2027, 12, 31)));
    }

    [Fact(DisplayName = "CT: threshold $100,000 and 200 retail sales in the twelve months ended September 30 (Conn. Gen. Stat. 12-407(a)(12))")]
    public void Connecticut_Threshold()
    {
        ThresholdRule threshold = Threshold("us-ct");
        Assert.Equal("CT", threshold.Region);
        Assert.Equal(100000m, threshold.Amount);
        Assert.Equal(ThresholdRule.Previous12Months, threshold.Basis);
        Assert.Contains("200", threshold.Text);
    }

    // ---- District of Columbia ----

    [Fact(DisplayName = "DC: 6% on 2027-09-30 (100.00 = 6.00, 250.00 = 15.00), 7% on 2027-10-01 (100.00 = 7.00, 250.00 = 17.50) (D.C. Code 47-2002(a): 6.0% before October 1, 2027, 7.0% beginning on October 1, 2027)")]
    public void DistrictOfColumbia_RateChange()
    {
        Assert.Equal(6.00m, Tax("us-dc-state", 100.00m, new DateTime(2027, 9, 30)));
        Assert.Equal(15.00m, Tax("us-dc-state", 250.00m, new DateTime(2027, 9, 30)));
        Assert.Equal(7.00m, Tax("us-dc-state", 100.00m, new DateTime(2027, 10, 1)));
        Assert.Equal(17.50m, Tax("us-dc-state", 250.00m, new DateTime(2027, 10, 1)));
    }

    [Fact(DisplayName = "DC: due the 20th after the period, annual filers October 20 (OTR Sales and Use Tax FAQs)")]
    public void DistrictOfColumbia_DueDates()
    {
        TaxAgencyRule agency = Rules.Agency("us-dc")!;
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.Yearly], agency.Frequencies);
        Assert.Equal(10, agency.DefaultYearStartMonth);

        Assert.Equal(new DateTime(2027, 2, 20), Due("us-dc", SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 4, 20), Due("us-dc", SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 10, 20), Due("us-dc", SalesTaxFrequency.Yearly, new DateTime(2027, 9, 30)));
    }

    [Fact(DisplayName = "DC: threshold more than $100,000 or more than 200 separate retail sales, previous or current calendar year (OTR Sales and Use Tax FAQs)")]
    public void DistrictOfColumbia_Threshold()
    {
        ThresholdRule threshold = Threshold("us-dc");
        Assert.Equal("DC", threshold.Region);
        Assert.Equal(100000m, threshold.Amount);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
        Assert.Contains("200", threshold.Text);
    }

    // ---- Florida ----

    [Fact(DisplayName = "FL: 100.00 at 6% = 6.00 and 19.99 = 1.20 (Florida DOR Sales and Use Tax page: general state sales tax rate is 6%)")]
    public void Florida_StandardSale()
    {
        Assert.Equal(6.00m, Tax("us-fl-state", 100.00m, new DateTime(2027, 3, 15)));
        Assert.Equal(1.20m, Tax("us-fl-state", 19.99m, new DateTime(2027, 3, 15)));
    }

    [Fact(DisplayName = "FL: due the 20th after the period (late after), a January return is late after February 20, a first quarter return after April 20 (Florida DOR Sales and Use Tax page, General Due Date)")]
    public void Florida_DueDates()
    {
        TaxAgencyRule agency = Rules.Agency("us-fl")!;
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.HalfYearly, SalesTaxFrequency.Yearly], agency.Frequencies);
        // Most new businesses are set up to file quarterly.
        Assert.Equal(SalesTaxFrequency.Quarterly, agency.DefaultFrequency);

        Assert.Equal(new DateTime(2027, 2, 20), Due("us-fl", SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 4, 20), Due("us-fl", SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 7, 20), Due("us-fl", SalesTaxFrequency.HalfYearly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2028, 1, 20), Due("us-fl", SalesTaxFrequency.Yearly, new DateTime(2027, 12, 31)));
    }

    [Fact(DisplayName = "FL: threshold taxable remote sales over $100,000 in the previous calendar year (Florida DOR Sales and Use Tax page, Taxes on Remote Sales)")]
    public void Florida_Threshold()
    {
        ThresholdRule threshold = Threshold("us-fl");
        Assert.Equal("FL", threshold.Region);
        Assert.Equal(100000m, threshold.Amount);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
    }

    // ---- Place of supply through the shared US file ----

    [Fact]
    public void FloridaSellerToAFloridaCustomer_GetsTheFloridaCode()
    {
        TaxChoice choice = Sale("Florida", "us-fl", "Florida");

        Assert.Equal("FL", choice.Place.Region);
        Assert.Equal("US:fl", choice.CodeId);
    }

    [Fact]
    public void CaliforniaSellerToAColoradoCustomer_IsUnregisteredInColorado()
    {
        TaxChoice choice = Sale("California", "us-ca", "Colorado");

        Assert.Equal("CO", choice.Place.Region);
        Assert.True(choice.Unregistered);
    }

    [Theory(DisplayName = "OTR sales and use tax FAQs, D.C. Code 47-2002(a)(3) and (3A) with 47-2002.02(2), D.C. Law 22-168: restaurant meals 10% and alcohol to take away 10.25% from October 1, 2018")]
    [InlineData("restaurantMeals", "US:dc-restaurant-meals", "10")]
    [InlineData("alcohol", "US:dc-alcohol", "10.25")]
    public void Dc_TypedSales_TakeTheirOwnRate(string kind, string codeId, string percent)
    {
        TaxChoice choice = SalesTaxTestRules.KindSale("US", "DC", ["us-dc"], "United States", "DC", kind, new DateTime(2027, 3, 15));

        Assert.Equal(codeId, choice.CodeId);
        Assert.Equal("us-dc", choice.OwedToAgencyId);
        Assert.Equal(decimal.Parse(percent, System.Globalization.CultureInfo.InvariantCulture), SalesTaxTestRules.PercentOf(Rules, codeId[3..], new DateTime(2018, 10, 1)));
        Assert.Equal(decimal.Parse(percent, System.Globalization.CultureInfo.InvariantCulture), SalesTaxTestRules.PercentOf(Rules, codeId[3..], new DateTime(2027, 10, 1)));
    }
}
