using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class UsStatesDRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 3, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("US");

    private static DateTime? Due(string st, SalesTaxFrequency frequency, DateTime periodEnd) =>
        SalesTaxDueDates.For(Rules, "us-" + st, periodEnd, frequency);

    private static decimal D(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }

    // Each rate is the state's own page or code: NY sales tax rates page, NCDOR rates page, ND Cent. Code 57-39.2-02.1(1), Ohio Sales and Use Tax page Info tab,
    // OTC Sales and Use Tax page, PA REV-717 p.4 "Tax Rate", RI Sales & Use Tax page, SCDOR Sales Tax page, SD Sales & Use Tax page, TN Sales and Use Tax page.
    // The tax on 1,000.00 is the percent times 1,000 by hand.
    [Theory]
    [InlineData("ny", "NY", "4", "40.00")]
    [InlineData("nc", "NC", "4.75", "47.50")]
    [InlineData("nd", "ND", "5", "50.00")]
    [InlineData("oh", "OH", "5.75", "57.50")]
    [InlineData("ok", "OK", "4.5", "45.00")]
    [InlineData("pa", "PA", "6", "60.00")]
    [InlineData("ri", "RI", "7", "70.00")]
    [InlineData("sc", "SC", "6", "60.00")]
    [InlineData("sd", "SD", "4.2", "42.00")]
    [InlineData("tn", "TN", "7", "70.00")]
    public void StandardSale_StateRateOnly(string st, string region, string percent, string taxOn1000)
    {
        TaxPartRule part = Rules.Part($"us-{st}-state")!;
        Assert.Equal($"us-{st}", part.AgencyId);
        Assert.Equal(0m, part.ClaimableShare);
        Assert.Equal(D(percent), part.PercentOn(SaleDate));
        Assert.Equal(D(taxOn1000), Math.Round(1000m * part.PercentOn(SaleDate)!.Value / 100m, 2, MidpointRounding.AwayFromZero));

        TaxCodeRule code = Rules.Code(st)!;
        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.Equal(region, code.Region);
        Assert.True(code.IsDefault);
        Assert.Equal([$"us-{st}-state"], code.Parts.Select(p => p.PartId));
    }

    [Theory]
    [InlineData("ny", "New York 4%")]
    [InlineData("nc", "North Carolina 4.75%")]
    [InlineData("sd", "South Dakota 4.2%")]
    [InlineData("oh", "Ohio 5.75%")]
    public void DefaultCodeName_ShowsTheRate(string st, string name)
    {
        var catalog = new TaxCodeCatalog(new CompanyData(), SalesTaxTestRules.Service("US"));

        Assert.Equal(name, catalog.Resolve("US:" + st, SaleDate)!.Name);
    }

    // No state in the group changed its rate in the last two years or announced a change: each page names one rate.
    [Theory]
    [InlineData("ny"), InlineData("nc"), InlineData("nd"), InlineData("oh"), InlineData("ok")]
    [InlineData("pa"), InlineData("ri"), InlineData("sc"), InlineData("tn")]
    public void StateRate_HasNoDatedChange(string st)
    {
        Assert.Single(Rules.Part($"us-{st}-state")!.Rates);
    }

    [Theory]
    [InlineData("2027-06-30", "4.2")]
    [InlineData("2027-07-01", "4.5")]
    public void SouthDakota_RateReturnsTo4Point5OnJuly2027(string date, string percent)
    {
        // SD DOR 2023 Legislative Updates: HB1137 repeals the rate reduction effective June 30, 2027.
        Assert.Equal(D(percent), Rules.Part("us-sd-state")!.PercentOn(DateTime.Parse(date)));
    }

    [Fact]
    public void Tennessee_FoodIsTaxedAtTheReducedStateRate()
    {
        // TN Due Dates and Tax Rates page: the sales tax rate on food is 4%.
        TaxPartRule part = Rules.Part("us-tn-groceries")!;
        Assert.Equal(4m, part.PercentOn(SaleDate));
        Assert.Equal(0m, part.ClaimableShare);
        TaxCodeRule code = Rules.Code("tn-groceries")!;
        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal("TN", code.Region);
        Assert.Equal("groceries", code.ProductKind);
        Assert.False(code.IsDefault);
    }

    [Theory]
    [InlineData("New York", "ny")]
    [InlineData("North Carolina", "nc")]
    [InlineData("North Dakota", "nd")]
    [InlineData("Ohio", "oh")]
    [InlineData("Oklahoma", "ok")]
    [InlineData("Pennsylvania", "pa")]
    [InlineData("Rhode Island", "ri")]
    [InlineData("South Carolina", "sc")]
    [InlineData("South Dakota", "sd")]
    [InlineData("Tennessee", "tn")]
    public void HomeSale_UsesTheStateDefaultCode(string state, string st)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "United States";
        data.Settings.Company.ProvinceState = state;
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "r1", Country = "US", AgencyId = "us-" + st, IsHome = true });
        data.Customers.Add(new Customer { Id = "c1", Address = new Address { Country = "United States", State = state } });
        SalesTaxRulesService rules = SalesTaxTestRules.Service("US");
        var chooser = new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules);

        TaxChoice choice = chooser.ForSale(new SaleContext(SaleDate, "c1", null, false));

        Assert.Equal("US:" + st, choice.CodeId);
        Assert.Equal(st.ToUpperInvariant(), choice.Place.Region);
    }

    [Theory]
    [InlineData("ny", "Monthly,Quarterly,Yearly", "Quarterly")]
    [InlineData("nc", "Monthly,Quarterly", "Monthly")]
    [InlineData("nd", "Monthly,Quarterly", "Quarterly")]
    [InlineData("oh", "Monthly,HalfYearly", "Monthly")]
    [InlineData("ok", "Monthly,HalfYearly", "Monthly")]
    [InlineData("pa", "Monthly,Quarterly,HalfYearly", "Monthly")]
    [InlineData("ri", "Monthly,Quarterly", "Monthly")]
    [InlineData("sc", "Monthly,Quarterly,Yearly", "Monthly")]
    [InlineData("sd", "Monthly", "Monthly")]
    [InlineData("tn", "Monthly,Quarterly,Yearly", "Monthly")]
    public void Agency_FrequenciesAndDefault(string st, string frequencies, string defaultFrequency)
    {
        TaxAgencyRule agency = Rules.Agency("us-" + st)!;
        Assert.Equal(st.ToUpperInvariant(), agency.Region);
        Assert.Equal("USD", agency.Currency);
        Assert.Equal(["regular"], agency.FilingMethods);
        Assert.False(agency.Optional);
        Assert.Equal(frequencies, string.Join(",", agency.Frequencies));
        Assert.Equal(defaultFrequency, agency.DefaultFrequency.ToString());
    }

    [Fact]
    public void NewYork_ReturnsAreDue20DaysAfterThePeriodAndQuartersRunFromMarch()
    {
        // TB-ST-275: due 20 days after the period; quarters are Mar-May, Jun-Aug, Sep-Nov, Dec-Feb; the annual return covers Mar 1 to Feb 28/29 and is due March 20.
        Assert.Equal(3, Rules.Agency("us-ny")!.DefaultYearStartMonth);
        Assert.Equal(new DateTime(2027, 2, 20), Due("ny", SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 4, 20), Due("ny", SalesTaxFrequency.Monthly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 6, 20), Due("ny", SalesTaxFrequency.Quarterly, new DateTime(2027, 5, 31)));
        Assert.Equal(new DateTime(2027, 12, 20), Due("ny", SalesTaxFrequency.Quarterly, new DateTime(2027, 11, 30)));
        Assert.Equal(new DateTime(2027, 3, 20), Due("ny", SalesTaxFrequency.Yearly, new DateTime(2027, 2, 28)));
        Assert.Equal(new DateTime(2028, 3, 20), Due("ny", SalesTaxFrequency.Yearly, new DateTime(2028, 2, 29)));
    }

    [Fact]
    public void NorthCarolina_MonthlyThe20th_QuarterlyTheLastDayOfTheNextMonth()
    {
        // NCDOR FAQ: quarterly returns are due the last day of January, April, July and October; monthly returns the 20th of the month following.
        Assert.Equal(new DateTime(2027, 2, 20), Due("nc", SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 4, 30), Due("nc", SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 7, 31), Due("nc", SalesTaxFrequency.Quarterly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2028, 1, 31), Due("nc", SalesTaxFrequency.Quarterly, new DateTime(2027, 12, 31)));
    }

    [Fact]
    public void NorthDakota_DueTheLastDayOfTheMonthAfterThePeriod()
    {
        // Cent. Code 57-39.2-12(1): quarterly on or before the last day of the next month; monthly from $333,000 of prior-year sales, on or before the last day of the next month.
        Assert.Equal(new DateTime(2027, 4, 30), Due("nd", SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2028, 1, 31), Due("nd", SalesTaxFrequency.Quarterly, new DateTime(2027, 12, 31)));
        Assert.Equal(new DateTime(2027, 2, 28), Due("nd", SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 3, 31), Due("nd", SalesTaxFrequency.Monthly, new DateTime(2027, 2, 28)));
    }

    [Fact]
    public void Ohio_DueThe23rd()
    {
        // Ohio Sales and Use Tax page File tab: monthly Jan 1-31 due Feb 23; semi-annual Jan 1-Jun 30 due Jul 23.
        Assert.Equal(new DateTime(2027, 2, 23), Due("oh", SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 7, 23), Due("oh", SalesTaxFrequency.HalfYearly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2028, 1, 23), Due("oh", SalesTaxFrequency.HalfYearly, new DateTime(2027, 12, 31)));
    }

    [Fact]
    public void Oklahoma_DueThe20th()
    {
        // OTC Help Center: due the 20th of the month after; semi-annual due July 20 for January to June and January 20 for July to December.
        Assert.Equal(new DateTime(2027, 2, 20), Due("ok", SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 7, 20), Due("ok", SalesTaxFrequency.HalfYearly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2028, 1, 20), Due("ok", SalesTaxFrequency.HalfYearly, new DateTime(2027, 12, 31)));
    }

    [Fact]
    public void Pennsylvania_SemiAnnualReturnsAreDueAugust20AndFebruary20()
    {
        // REV-717 p.4: monthly and quarterly due the 20th after the period; semi-annual due August 20th for January to June and February 20th for July to December.
        Assert.Equal(new DateTime(2027, 2, 20), Due("pa", SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 4, 20), Due("pa", SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 8, 20), Due("pa", SalesTaxFrequency.HalfYearly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2028, 2, 20), Due("pa", SalesTaxFrequency.HalfYearly, new DateTime(2027, 12, 31)));
    }

    [Fact]
    public void RhodeIsland_MonthlyThe20th_QuarterlyTheLastDayOfJulyOctoberJanuaryApril()
    {
        // RI Sales & Use Tax page: monthly on or before the 20th; quarterly returns are due on the last days of July, October, January and April for the prior three months.
        Assert.Equal(new DateTime(2027, 2, 20), Due("ri", SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 4, 30), Due("ri", SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 7, 31), Due("ri", SalesTaxFrequency.Quarterly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2027, 10, 31), Due("ri", SalesTaxFrequency.Quarterly, new DateTime(2027, 9, 30)));
        Assert.Equal(new DateTime(2028, 1, 31), Due("ri", SalesTaxFrequency.Quarterly, new DateTime(2027, 12, 31)));
    }

    [Fact]
    public void SouthCarolina_DueThe20th()
    {
        // SCDOR Sales Tax page schedules: January 31 is due February 20; March 31 quarterly April 20; December 31 annual January 20.
        Assert.Equal(new DateTime(2027, 2, 20), Due("sc", SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 4, 20), Due("sc", SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2028, 1, 20), Due("sc", SalesTaxFrequency.Yearly, new DateTime(2027, 12, 31)));
    }

    [Fact]
    public void SouthDakota_ReturnsDueThe20th()
    {
        // SD DOR Filing and Paying Taxes Online Help: returns filed electronically are due the 20th of the month.
        Assert.Equal(new DateTime(2027, 2, 20), Due("sd", SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 12, 20), Due("sd", SalesTaxFrequency.Monthly, new DateTime(2027, 11, 30)));
    }

    [Fact]
    public void Tennessee_DueThe20th()
    {
        // TN Due Dates and Tax Rates page: monthly the 20th after the period; quarterly January 20, April 20, July 20, October 20; annually January 20.
        Assert.Equal(new DateTime(2027, 2, 20), Due("tn", SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 4, 20), Due("tn", SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 10, 20), Due("tn", SalesTaxFrequency.Quarterly, new DateTime(2027, 9, 30)));
        Assert.Equal(new DateTime(2028, 1, 20), Due("tn", SalesTaxFrequency.Yearly, new DateTime(2027, 12, 31)));
    }

    // The amounts are on the pages: NY TB-ST-175 ($500,000 and more than 100 sales in the previous four quarters), NCDOR remote sales FAQ, ND Cent. Code 57-39.2-02.2,
    // Ohio Register tab, OTC Help Center, REV-717 p.1, SCDOR Remote Sellers, SD Sales & Use Tax page, TN Out of State Dealers page. Rhode Island's page names no amount.
    [Theory]
    [InlineData("ny", "500000", "previous12Months")]
    [InlineData("nc", "100000", "calendarYear")]
    [InlineData("nd", "100000", "calendarYear")]
    [InlineData("oh", "100000", "calendarYear")]
    [InlineData("ok", "100000", "calendarYear")]
    [InlineData("pa", "100000", "calendarYear")]
    [InlineData("sc", "100000", "calendarYear")]
    [InlineData("sd", "100000", "calendarYear")]
    [InlineData("tn", "100000", "previous12Months")]
    public void Thresholds(string st, string amount, string basis)
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds, t => t.AgencyId == "us-" + st);
        Assert.Equal(st.ToUpperInvariant(), threshold.Region);
        Assert.Equal(D(amount), threshold.Amount);
        Assert.Equal("USD", threshold.Currency);
        Assert.Equal(basis, threshold.Basis);
        Assert.Contains("$" + string.Format(CultureInfo.InvariantCulture, "{0:N2}", D(amount)), threshold.Text);
    }

    [Fact]
    public void NewYorkThreshold_TextNamesTheSalesCount()
    {
        Assert.Contains("100 sales", Assert.Single(Rules.Thresholds, t => t.AgencyId == "us-ny").Text);
    }

    [Fact]
    public void RhodeIsland_HasNoThresholdInItsSources()
    {
        Assert.DoesNotContain(Rules.Thresholds, t => t.AgencyId == "us-ri");
    }

    [Fact]
    public void Sources_AreListedForEveryState()
    {
        foreach (string st in new[] { "NY", "NC", "ND", "OH", "OK", "PA", "RI", "SC", "SD", "TN" })
        {
            Assert.Contains(Rules.Sources, s => s.File.StartsWith($"US/{st}/", StringComparison.Ordinal));
        }
    }
}
