using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

/// <summary>US states TX, UT, VT, VA, WA, WV, WI, WY, plus DE, MT, NH and OR, which have no general sales tax.</summary>
public class UsStatesERulesTests
{
    private static readonly DateTime SaleDate = new(2027, 3, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("US");

    private static DateTime? Due(string agencyId, SalesTaxFrequency frequency, DateTime periodEnd) =>
        SalesTaxDueDates.For(Rules, agencyId, periodEnd, frequency);

    private static DateTime D(int year, int month, int day) => new(year, month, day);

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }

    [Fact]
    public void Basics_StillReadyAfterTheStatesAreAdded()
    {
        Assert.Equal("USD", Rules.Currency);
        Assert.False(Rules.PricesIncludeTax);
    }

    // Each row: state, agency id, the state's own rate on 2027-03-15, and the page the rate is read from.
    // TX comptroller sales page: 6.25 percent. UT Code 59-12-103(2)(a)(i): 4.70% plus the 0.15% of (6)(a). VT Department of Taxes sales page: 6%.
    // VA PD 13-175: state part 4.3%. WA DOR retail sales tax page: 6.5%. WV Code 11-15-3(b): six cents on the dollar. WI Pub 201 p.32: 5%. WY 39-15-104(a) and (b): 3% plus 1%.
    [Theory]
    [InlineData("TX", "tx", "6.25")]
    [InlineData("UT", "ut", "4.85")]
    [InlineData("VT", "vt", "6")]
    [InlineData("VA", "va", "4.3")]
    [InlineData("WA", "wa", "6.5")]
    [InlineData("WV", "wv", "6")]
    [InlineData("WI", "wi", "5")]
    [InlineData("WY", "wy", "4")]
    public void StateRate_DefaultCodeAndPart(string region, string id, string percent)
    {
        decimal expected = decimal.Parse(percent, CultureInfo.InvariantCulture);

        TaxPartRule part = Rules.Part($"us-{id}-state")!;
        Assert.Equal($"us-{id}", part.AgencyId);
        Assert.Equal(0m, part.ClaimableShare);
        Assert.Equal(expected, part.PercentOn(SaleDate));
        Assert.Null(part.AgencyForHomeRegion);

        TaxCodeRule code = Rules.Code(id)!;
        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.Equal(region, code.Region);
        Assert.True(code.IsDefault);
        Assert.Equal([$"us-{id}-state"], code.Parts.Select(p => p.PartId));
        Assert.Contains("{rate}", code.Name);

        TaxAgencyRule agency = Rules.Agency($"us-{id}")!;
        Assert.Equal(region, agency.Region);
        Assert.Equal("USD", agency.Currency);
        Assert.False(agency.Optional);
    }

    [Fact]
    public void Virginia_StateRateIs4Point3FromJuly12013()
    {
        // PD 13-175: "Effective July 1, 2013, the rate of the state Retail Sales and Use Tax increased from 4% to 4.3%."
        TaxPartRule part = Rules.Part("us-va-state")!;
        Assert.Null(part.PercentOn(D(2013, 6, 30)));
        Assert.Equal(4.3m, part.PercentOn(D(2013, 7, 1)));
        Assert.Equal(4.3m, part.PercentOn(D(2026, 12, 22)));
    }

    [Fact]
    public void Wyoming_StateRateIs4PercentFromJuly11993()
    {
        // W.S. 39-15-104(b): effective July 1, 1993 the 1% is added to the 3% of (a) and administered as 4%.
        TaxPartRule part = Rules.Part("us-wy-state")!;
        Assert.Null(part.PercentOn(D(1993, 6, 30)));
        Assert.Equal(4m, part.PercentOn(D(1993, 7, 1)));
        Assert.Equal(4m, part.PercentOn(D(2027, 3, 15)));
    }

    [Theory]
    [InlineData("tx", "Texas")]
    [InlineData("ut", "Utah")]
    [InlineData("vt", "Vermont")]
    [InlineData("va", "Virginia")]
    [InlineData("wa", "Washington")]
    [InlineData("wv", "West Virginia")]
    [InlineData("wi", "Wisconsin")]
    [InlineData("wy", "Wyoming")]
    public void DefaultCode_NameReadsTheStateAndTheRate(string id, string state)
    {
        TaxCodeRule code = Rules.Code(id)!;
        Assert.Equal($"{state} {{rate}}", code.Name);
    }

    [Fact]
    public void Frequencies_AsEachStateAssignsThem()
    {
        // TX comptroller: monthly, quarterly or yearly. UT sales page: quarterly or monthly. VT: monthly, quarterly or annual.
        // VA: monthly or quarterly. WA frequencies page: annual, quarterly or monthly. WV Code 11-15-16(a): monthly. WI Pub 201 p.28: monthly, quarterly or annually, generally quarterly. WY 39-15-107(a)(i): monthly, or quarterly or annual under $150.
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.Yearly], Rules.Agency("us-tx")!.Frequencies);
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly], Rules.Agency("us-ut")!.Frequencies);
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.Yearly], Rules.Agency("us-vt")!.Frequencies);
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly], Rules.Agency("us-va")!.Frequencies);
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.Yearly], Rules.Agency("us-wa")!.Frequencies);
        Assert.Equal([SalesTaxFrequency.Monthly], Rules.Agency("us-wv")!.Frequencies);
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.Yearly], Rules.Agency("us-wi")!.Frequencies);
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.Yearly], Rules.Agency("us-wy")!.Frequencies);

        Assert.Equal(SalesTaxFrequency.Quarterly, Rules.Agency("us-wi")!.DefaultFrequency);
        foreach (string id in new[] { "tx", "ut", "vt", "va", "wa", "wv", "wy" })
        {
            Assert.Equal(SalesTaxFrequency.Monthly, Rules.Agency($"us-{id}")!.DefaultFrequency);
        }
    }

    [Fact]
    public void FilingMethods_WashingtonAllowsCashReceipts_OthersAreRegular()
    {
        // WAC 458-20-199(2): a seller whose books are kept on cash receipts may report on that basis.
        Assert.Equal(["regular", "cash-allowed"], Rules.Agency("us-wa")!.FilingMethods);
        foreach (string id in new[] { "tx", "ut", "vt", "va", "wv", "wi", "wy" })
        {
            Assert.Equal(["regular"], Rules.Agency($"us-{id}")!.FilingMethods);
        }
    }

    // TX comptroller sales page: monthly on the 20th of the next month ("April sales tax report is due May 20"); quarterly April 20, July 20, Oct. 20, Jan. 20; yearly Jan. 20.
    [Fact]
    public void Texas_DueThe20th()
    {
        Assert.Equal(D(2027, 5, 20), Due("us-tx", SalesTaxFrequency.Monthly, D(2027, 4, 30)));
        Assert.Equal(D(2027, 2, 20), Due("us-tx", SalesTaxFrequency.Monthly, D(2027, 1, 31)));
        Assert.Equal(D(2027, 4, 20), Due("us-tx", SalesTaxFrequency.Quarterly, D(2027, 3, 31)));
        Assert.Equal(D(2027, 7, 20), Due("us-tx", SalesTaxFrequency.Quarterly, D(2027, 6, 30)));
        Assert.Equal(D(2027, 10, 20), Due("us-tx", SalesTaxFrequency.Quarterly, D(2027, 9, 30)));
        Assert.Equal(D(2028, 1, 20), Due("us-tx", SalesTaxFrequency.Quarterly, D(2027, 12, 31)));
        Assert.Equal(D(2028, 1, 20), Due("us-tx", SalesTaxFrequency.Yearly, D(2027, 12, 31)));
        Assert.Equal(D(2024, 7, 20), Due("us-tx", SalesTaxFrequency.Quarterly, D(2024, 6, 30)));
    }

    // UT sales page: returns are due the last day of the month after the period; quarterly due April 30, July 31, October 31, January 31.
    [Fact]
    public void Utah_DueTheLastDayOfTheNextMonth()
    {
        Assert.Equal(D(2027, 2, 28), Due("us-ut", SalesTaxFrequency.Monthly, D(2027, 1, 31)));
        Assert.Equal(D(2027, 4, 30), Due("us-ut", SalesTaxFrequency.Monthly, D(2027, 3, 31)));
        Assert.Equal(D(2027, 4, 30), Due("us-ut", SalesTaxFrequency.Quarterly, D(2027, 3, 31)));
        Assert.Equal(D(2027, 7, 31), Due("us-ut", SalesTaxFrequency.Quarterly, D(2027, 6, 30)));
        Assert.Equal(D(2027, 10, 31), Due("us-ut", SalesTaxFrequency.Quarterly, D(2027, 9, 30)));
        Assert.Equal(D(2028, 1, 31), Due("us-ut", SalesTaxFrequency.Quarterly, D(2027, 12, 31)));
    }

    // VT sales page: monthly due the 25th of the next month (June is due July 25); the 2026 table shows 12/31/2026 due 1/25/2027 for all three frequencies.
    [Fact]
    public void Vermont_DueThe25th()
    {
        Assert.Equal(D(2027, 7, 25), Due("us-vt", SalesTaxFrequency.Monthly, D(2027, 6, 30)));
        Assert.Equal(D(2027, 1, 25), Due("us-vt", SalesTaxFrequency.Monthly, D(2026, 12, 31)));
        Assert.Equal(D(2027, 1, 25), Due("us-vt", SalesTaxFrequency.Quarterly, D(2026, 12, 31)));
        Assert.Equal(D(2027, 4, 25), Due("us-vt", SalesTaxFrequency.Quarterly, D(2027, 3, 31)));
        Assert.Equal(D(2027, 1, 25), Due("us-vt", SalesTaxFrequency.Yearly, D(2026, 12, 31)));
        Assert.Equal(D(2028, 1, 25), Due("us-vt", SalesTaxFrequency.Yearly, D(2027, 12, 31)));
    }

    // VA sales page: returns are due the 20th of the month following the close of the filing period.
    [Fact]
    public void Virginia_DueThe20th()
    {
        Assert.Equal(D(2027, 2, 20), Due("us-va", SalesTaxFrequency.Monthly, D(2027, 1, 31)));
        Assert.Equal(D(2028, 1, 20), Due("us-va", SalesTaxFrequency.Monthly, D(2027, 12, 31)));
        Assert.Equal(D(2027, 4, 20), Due("us-va", SalesTaxFrequency.Quarterly, D(2027, 3, 31)));
        Assert.Equal(D(2027, 10, 20), Due("us-va", SalesTaxFrequency.Quarterly, D(2027, 9, 30)));
    }

    // WA frequencies page: monthly due the 25th (June is due July 25); quarterly due the end of the month after the quarter (Q1 is due April 30); annual due April 15 (2019 return due April 15, 2020).
    [Fact]
    public void Washington_DueByFrequency()
    {
        Assert.Equal(D(2027, 7, 25), Due("us-wa", SalesTaxFrequency.Monthly, D(2027, 6, 30)));
        Assert.Equal(D(2027, 2, 25), Due("us-wa", SalesTaxFrequency.Monthly, D(2027, 1, 31)));
        Assert.Equal(D(2027, 4, 30), Due("us-wa", SalesTaxFrequency.Quarterly, D(2027, 3, 31)));
        Assert.Equal(D(2027, 7, 31), Due("us-wa", SalesTaxFrequency.Quarterly, D(2027, 6, 30)));
        Assert.Equal(D(2028, 1, 31), Due("us-wa", SalesTaxFrequency.Quarterly, D(2027, 12, 31)));
        Assert.Equal(D(2028, 4, 15), Due("us-wa", SalesTaxFrequency.Yearly, D(2027, 12, 31)));
    }

    // WV Code 11-15-16(a) and (c): due on or before the twentieth day of the month after the month the tax accrued.
    [Fact]
    public void WestVirginia_DueThe20th()
    {
        Assert.Equal(D(2027, 2, 20), Due("us-wv", SalesTaxFrequency.Monthly, D(2027, 1, 31)));
        Assert.Equal(D(2027, 7, 20), Due("us-wv", SalesTaxFrequency.Monthly, D(2027, 6, 30)));
        Assert.Equal(D(2028, 1, 20), Due("us-wv", SalesTaxFrequency.Monthly, D(2027, 12, 31)));
    }

    // WI Pub 201 p.30: due the last day of the month after the period ("January return must be filed by February 28").
    [Fact]
    public void Wisconsin_DueTheLastDayOfTheNextMonth()
    {
        Assert.Equal(D(2027, 2, 28), Due("us-wi", SalesTaxFrequency.Monthly, D(2027, 1, 31)));
        Assert.Equal(D(2027, 4, 30), Due("us-wi", SalesTaxFrequency.Quarterly, D(2027, 3, 31)));
        Assert.Equal(D(2027, 7, 31), Due("us-wi", SalesTaxFrequency.Quarterly, D(2027, 6, 30)));
        Assert.Equal(D(2028, 1, 31), Due("us-wi", SalesTaxFrequency.Yearly, D(2027, 12, 31)));
    }

    // WY 39-15-107(a)(i): on or before the last day of each month for the preceding month; a quarterly or annual return is due the last day of the month after the quarter or year.
    [Fact]
    public void Wyoming_DueTheLastDayOfTheNextMonth()
    {
        Assert.Equal(D(2027, 2, 28), Due("us-wy", SalesTaxFrequency.Monthly, D(2027, 1, 31)));
        Assert.Equal(D(2028, 2, 29), Due("us-wy", SalesTaxFrequency.Monthly, D(2028, 1, 31)));
        Assert.Equal(D(2027, 4, 30), Due("us-wy", SalesTaxFrequency.Quarterly, D(2027, 3, 31)));
        Assert.Equal(D(2028, 1, 31), Due("us-wy", SalesTaxFrequency.Yearly, D(2027, 12, 31)));
    }

    // TX remote sellers page: $500,000 in the preceding twelve calendar months. UT remote sellers page: more than $100,000 in the previous or current calendar year.
    // VT sales page: $100,000 or 200 transactions in any preceding twelve months. VA nexus page, WA remote sellers page, WI Pub 201 p.15, WY 39-15-501(a)(i): $100,000, current or preceding calendar year.
    // WV remote sellers page: the small seller exception covers sales of no more than $100,000 in a calendar year.
    [Theory]
    [InlineData("us-tx", "TX", "500000", "previous12Months")]
    [InlineData("us-ut", "UT", "100000", "calendarYear")]
    [InlineData("us-vt", "VT", "100000", "previous12Months")]
    [InlineData("us-va", "VA", "100000", "calendarYear")]
    [InlineData("us-wa", "WA", "100000", "calendarYear")]
    [InlineData("us-wv", "WV", "100000", "calendarYear")]
    [InlineData("us-wi", "WI", "100000", "calendarYear")]
    [InlineData("us-wy", "WY", "100000", "calendarYear")]
    public void Thresholds(string agencyId, string region, string amount, string basis)
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds, t => t.AgencyId == agencyId);

        Assert.Equal(region, threshold.Region);
        Assert.Equal(decimal.Parse(amount, CultureInfo.InvariantCulture), threshold.Amount);
        Assert.Equal("USD", threshold.Currency);
        Assert.Equal(basis, threshold.Basis);
        Assert.False(string.IsNullOrWhiteSpace(threshold.Text));
        Assert.Contains(region == "TX" ? "500,000.00" : "100,000.00", threshold.Text);
    }

    [Theory]
    [InlineData("VT", "200")]
    [InlineData("VA", "200")]
    [InlineData("WV", "200")]
    public void Thresholds_TransactionCountIsInTheTextOnly(string region, string count)
    {
        // VT sales page, VA nexus page and WV remote sellers page each add a 200 transaction test next to the $100,000.
        ThresholdRule threshold = Assert.Single(Rules.Thresholds, t => t.Region == region);
        Assert.Contains(count, threshold.Text);
    }

    [Fact]
    public void Thresholds_WvCollectsOnDollarsOrTransactions()
    {
        // WV remote sellers page: register at $100,000 in sales or 200 transactions, so either test alone triggers collection.
        ThresholdRule threshold = Assert.Single(Rules.Thresholds, t => t.Region == "WV");
        Assert.Contains("$100,000.00 or reach 200 transactions", threshold.Text);
        Assert.DoesNotContain("100,000.00 and", threshold.Text);
    }

    [Theory]
    [InlineData("DE")]
    [InlineData("MT")]
    [InlineData("OR")]
    public void NoSalesTaxStates_HaveNoAgencyPartCodeOrThreshold(string region)
    {
        // DE gross receipts tax FAQ (levied on the seller), MT sales tax guidance, NH taxes at a glance and OR sales tax page: no general sales tax.
        Assert.DoesNotContain(Rules.Agencies, a => a.Region == region);
        Assert.DoesNotContain(Rules.Codes, c => c.Region == region);
        Assert.DoesNotContain(Rules.Thresholds, t => t.Region == region);
        Assert.DoesNotContain(Rules.Parts, p => p.Id.StartsWith($"us-{region.ToLowerInvariant()}-", StringComparison.Ordinal));
        Assert.NotNull(Rules.Code("none"));
    }

    [Fact]
    public void NewHampshire_HasNoDefaultCodeOrThreshold_OnlyItsMealsAndRoomsCodes()
    {
        // NH taxes at a glance: no general sales tax; the Meals and Rooms (Rentals) Tax applies to meals and rooms only.
        Assert.DoesNotContain(Rules.Codes, c => c.Region == "NH" && c.IsDefault);
        Assert.DoesNotContain(Rules.Thresholds, t => t.Region == "NH");
        Assert.Equal(["accommodation", "restaurantMeals"], Rules.Codes.Where(c => c.Region == "NH").Select(c => c.ProductKind).Order());
        Assert.True(Rules.Agency("us-nh")!.Optional);
    }

    [Theory]
    [InlineData("US/DE/de-gross-receipts-tax-faqs.html")]
    [InlineData("US/MT/mt-general-sales-tax.html")]
    [InlineData("US/NH/nh-dra-taxes-at-a-glance.txt")]
    [InlineData("US/OR/or-sales-tax-in-oregon.html")]
    [InlineData("US/TX/tx-rates.html")]
    [InlineData("US/UT/ut-code-59-12-103.html")]
    [InlineData("US/VT/vt-rates.html")]
    [InlineData("US/VA/va-tax-ruling-13-175-state-rate-4.3-from-2013-07-01.txt")]
    [InlineData("US/WA/wa-retail.html")]
    [InlineData("US/WV/wv-code-11-15-3.html")]
    [InlineData("US/WI/wi-pub-201.pdf")]
    [InlineData("US/WY/wy-statutes-title39.pdf")]
    public void EveryStateFileListsItsOfficialSource(string file)
    {
        RulesSource source = Assert.Single(Rules.Sources, s => s.File == file);
        Assert.StartsWith("https://", source.Url);
        Assert.False(string.IsNullOrWhiteSpace(source.Title));
    }

    [Theory]
    [InlineData("Texas", "TX", "tx")]
    [InlineData("Utah", "UT", "ut")]
    [InlineData("Vermont", "VT", "vt")]
    [InlineData("Virginia", "VA", "va")]
    [InlineData("Washington", "WA", "wa")]
    [InlineData("West Virginia", "WV", "wv")]
    [InlineData("Wisconsin", "WI", "wi")]
    [InlineData("Wyoming", "WY", "wy")]
    public void Place_HomeSale_IsTheStatesDefaultCodeOwedToItsAgency(string state, string region, string id)
    {
        CompanyData data = Company("United States", state, Registration($"us-{id}"));
        string customer = AddCustomer(data, "United States", state);

        TaxChoice choice = Sale(data, customer);

        Assert.Equal("US", choice.Place.Country);
        Assert.Equal(region, choice.Place.Region);
        Assert.Equal($"US:{id}", choice.CodeId);
        Assert.Equal($"us-{id}", choice.OwedToAgencyId);
        Assert.False(choice.Unregistered);
    }

    [Theory]
    [InlineData("Texas", "Utah", "UT")]
    [InlineData("Wyoming", "Washington", "WA")]
    public void Place_SaleToAnotherCheckedState_IsThatStateAndUnregisteredThere(string home, string customerState, string region)
    {
        string homeId = home == "Texas" ? "us-tx" : "us-wy";
        CompanyData data = Company("United States", home, Registration(homeId));
        string customer = AddCustomer(data, "United States", customerState);

        TaxChoice choice = Sale(data, customer);

        Assert.Equal(region, choice.Place.Region);
        Assert.True(choice.Unregistered);
    }

    [Theory]
    [InlineData("Delaware", "DE")]
    [InlineData("Montana", "MT")]
    [InlineData("New Hampshire", "NH")]
    [InlineData("Oregon", "OR")]
    public void Place_HomeSaleInANoSalesTaxState_IsNoTax(string state, string region)
    {
        CompanyData data = Company("United States", state);
        string customer = AddCustomer(data, "United States", state);

        TaxChoice choice = Sale(data, customer);

        Assert.Equal(region, choice.Place.Region);
        Assert.Equal("US:none", choice.CodeId);
    }

    [Fact]
    public void Place_ExportFromAStateIsStillAnExport()
    {
        CompanyData data = Company("United States", "Washington", Registration("us-wa"));
        string customer = AddCustomer(data, "Canada", "Ontario");

        TaxChoice choice = Sale(data, customer);

        Assert.Equal("US:export", choice.CodeId);
        Assert.Equal("WA", choice.Place.Region);
    }

    private static CompanyData Company(string country, string region, params TaxRegistration[] registrations)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = country;
        data.Settings.Company.ProvinceState = region;
        data.Settings.Company.SalesTaxRegistrations.AddRange(registrations);
        return data;
    }

    private static TaxRegistration Registration(string agencyId) =>
        new() { Id = Guid.NewGuid().ToString("N"), Country = "US", AgencyId = agencyId, IsHome = true };

    private static string AddCustomer(CompanyData data, string country, string state)
    {
        var customer = new Customer
        {
            Id = "cus-" + (data.Customers.Count + 1),
            Address = new Address { Country = country, State = state }
        };
        data.Customers.Add(customer);
        return customer.Id;
    }

    private static TaxChoice Sale(CompanyData data, string customerId)
    {
        SalesTaxRulesService rules = SalesTaxTestRules.Service("US");
        var chooser = new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules);
        return chooser.ForSale(new SaleContext(SaleDate, customerId, null, false));
    }
}
