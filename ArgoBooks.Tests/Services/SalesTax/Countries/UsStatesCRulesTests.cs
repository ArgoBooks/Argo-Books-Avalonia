using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

// Maryland, Massachusetts, Michigan, Minnesota, Mississippi, Missouri, Nebraska and New Jersey (Nevada and New Mexico have no file: their saved pages give no due date and no state rate). Every expected value is read from the official pages saved under Sales tax sources\US\{ST}\.
public class UsStatesCRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 3, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("US");

    private static DateTime? Due(string agencyId, SalesTaxFrequency frequency, DateTime periodEnd) =>
        SalesTaxDueDates.For(Rules, agencyId, periodEnd, frequency);

    private static DateTime D(string iso) => DateTime.ParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static SalesTaxFrequency F(string name) => Enum.Parse<SalesTaxFrequency>(name);

    private static CompanyData Company(string state, string agencyId)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "United States";
        data.Settings.Company.ProvinceState = state;
        data.Settings.Company.SalesTaxRegistrations.Add(
            new TaxRegistration { Id = Guid.NewGuid().ToString("N"), Country = "US", AgencyId = agencyId, IsHome = true });
        return data;
    }

    private static string AddCustomer(CompanyData data, string state)
    {
        var customer = new Customer { Id = "cus-" + (data.Customers.Count + 1), Address = new Address { Country = "United States", State = state } };
        data.Customers.Add(customer);
        return customer.Id;
    }

    private static TaxChoice Sale(CompanyData data, string customerId)
    {
        SalesTaxRulesService rules = SalesTaxTestRules.Service("US");
        var chooser = new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules);
        return chooser.ForSale(new SaleContext(SaleDate, customerId, null, false));
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }

    // NV: the saved pages give a rate and thresholds but no due date. NM: no state gross receipts rate, due date or frequency page could be read.
    [Theory]
    [InlineData("us-nv")]
    [InlineData("us-nm")]
    public void StatesWithoutOfficialFigures_HaveNoAgency(string agencyId)
    {
        Assert.Null(Rules.Agency(agencyId));
    }

    [Theory]
    [InlineData("us-md", "MD", "Comptroller of Maryland")]
    [InlineData("us-ma", "MA", "Massachusetts Department of Revenue")]
    [InlineData("us-mi", "MI", "Michigan Department of Treasury")]
    [InlineData("us-mn", "MN", "Minnesota Department of Revenue")]
    [InlineData("us-ms", "MS", "Mississippi Department of Revenue")]
    [InlineData("us-mo", "MO", "Missouri Department of Revenue")]
    [InlineData("us-ne", "NE", "Nebraska Department of Revenue")]
    [InlineData("us-nj", "NJ", "New Jersey Division of Taxation")]
    public void Agency_IsTheStatesOwn(string agencyId, string region, string name)
    {
        TaxAgencyRule agency = Rules.Agency(agencyId)!;

        Assert.Equal(region, agency.Region);
        Assert.Equal(name, agency.Name);
        Assert.Equal("USD", agency.Currency);
        Assert.False(agency.Optional);
        Assert.Equal(agencyId == "us-nj" ? SalesTaxFrequency.Quarterly : SalesTaxFrequency.Monthly, agency.DefaultFrequency);
    }

    // MD due dates table: monthly and quarterly. MA guide: annual, quarterly, monthly. MI: monthly, quarterly, annual. MN filing information: annually, quarterly, monthly.
    // MS reporting requirements: annual, quarterly, monthly. MO filing FAQ: monthly, quarterly, annual. NE Reg-1-010.02: annual, quarterly, monthly. NJ filing page: quarterly ST-50 and monthly vouchers.
    [Theory]
    [InlineData("us-md", "Monthly,Quarterly")]
    [InlineData("us-ma", "Monthly,Quarterly,Yearly")]
    [InlineData("us-mi", "Monthly,Quarterly,Yearly")]
    [InlineData("us-mn", "Monthly,Quarterly,Yearly")]
    [InlineData("us-ms", "Monthly,Quarterly,Yearly")]
    [InlineData("us-mo", "Monthly,Quarterly,Yearly")]
    [InlineData("us-ne", "Monthly,Quarterly,Yearly")]
    [InlineData("us-nj", "Monthly,Quarterly")]
    public void Frequencies(string agencyId, string expected)
    {
        TaxAgencyRule agency = Rules.Agency(agencyId)!;

        Assert.Equal(expected.Split(',').Select(F), agency.Frequencies);
        Assert.All(agency.Frequencies, f => Assert.NotNull(Due(agencyId, f, new DateTime(2027, 12, 31))));
    }

    // No saved page of these states lets a seller report on cash receipts (MS: "Total sales basis is required").
    [Theory]
    [InlineData("us-md")]
    [InlineData("us-ma")]
    [InlineData("us-mi")]
    [InlineData("us-mn")]
    [InlineData("us-ms")]
    [InlineData("us-mo")]
    [InlineData("us-ne")]
    [InlineData("us-nj")]
    public void CashBasis_NotOffered(string agencyId)
    {
        Assert.Equal(["regular"], Rules.Agency(agencyId)!.FilingMethods);
    }

    // MD guidance: 6 percent effective January 3, 2008. NJ rates page: 7% July 15, 2006 through December 31, 2016, 6.875% through December 31, 2017, 6.625% on January 1, 2018.
    [Theory]
    [InlineData("us-md-state", "2008-01-02", null)]
    [InlineData("us-md-state", "2008-01-03", "6")]
    [InlineData("us-nj-state", "2006-07-14", null)]
    [InlineData("us-nj-state", "2006-07-15", "7")]
    [InlineData("us-nj-state", "2016-12-31", "7")]
    [InlineData("us-nj-state", "2017-01-01", "6.875")]
    [InlineData("us-nj-state", "2017-12-31", "6.875")]
    [InlineData("us-nj-state", "2018-01-01", "6.625")]
    [InlineData("us-nj-state", "2029-12-31", "6.625")]
    public void RateChanges_DayBeforeAndDayOf(string partId, string date, string? percent)
    {
        decimal? expected = percent == null ? null : decimal.Parse(percent, CultureInfo.InvariantCulture);

        Assert.Equal(expected, Rules.Parts.Single(p => p.Id == partId).PercentOn(D(date)));
    }

    // MD 6%, MA 6.25%, MI 6%, MN general rate 6.875%, MS 7%, MO 4.225%, NE 5.5%, NJ 6.625%.
    // Tax on a 200.00 sale by hand: x 6% = 12.00, x 6.25% = 12.50, x 6.875% = 13.75, x 7% = 14.00, x 4.225% = 8.45, x 5.5% = 11.00, x 6.625% = 13.25.
    [Theory]
    [InlineData("md", "us-md", "us-md-state", "6", "12.00")]
    [InlineData("ma", "us-ma", "us-ma-state", "6.25", "12.50")]
    [InlineData("mi", "us-mi", "us-mi-state", "6", "12.00")]
    [InlineData("mn", "us-mn", "us-mn-state", "6.875", "13.75")]
    [InlineData("ms", "us-ms", "us-ms-state", "7", "14.00")]
    [InlineData("mo", "us-mo", "us-mo-state", "4.225", "8.45")]
    [InlineData("ne", "us-ne", "us-ne-state", "5.5", "11.00")]
    [InlineData("nj", "us-nj", "us-nj-state", "6.625", "13.25")]
    public void StateCode_IsTheOnlyPartAtTheStateRate(string codeId, string agencyId, string partId, string percent, string taxOn200)
    {
        TaxCodeRule code = Rules.Code(codeId)!;
        TaxPartRule part = Rules.Parts.Single(p => p.Id == partId);
        decimal rate = decimal.Parse(percent, CultureInfo.InvariantCulture);

        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.True(code.IsDefault);
        Assert.Equal(codeId.ToUpperInvariant(), code.Region);
        Assert.Equal([partId], code.Parts.Select(p => p.PartId));
        Assert.Equal(agencyId, part.AgencyId);
        Assert.Equal(0m, part.ClaimableShare);
        Assert.Equal(rate, part.PercentOn(SaleDate));
        Assert.Equal(decimal.Parse(taxOn200, CultureInfo.InvariantCulture), Math.Round(200m * rate / 100m, 2, MidpointRounding.AwayFromZero));
    }

    [Theory]
    [InlineData("md", "Maryland 6%")]
    [InlineData("mn", "Minnesota 6.875%")]
    [InlineData("mo", "Missouri 4.225%")]
    [InlineData("nj", "New Jersey 6.625%")]
    public void CodeNames_ShowTheRate(string codeId, string expected)
    {
        ResolvedTaxCode resolved = new TaxCodeCatalog(new CompanyData(), SalesTaxTestRules.Service("US")).Resolve("US:" + codeId, SaleDate)!;

        Assert.Equal(expected, resolved.Name);
    }

    // MS sales tax rates page: groceries (food and drink eligible to be purchased with SNAP benefits) 5%, so 200.00 gives 10.00.
    [Fact]
    public void Mississippi_GroceriesAreFivePercent()
    {
        TaxCodeRule code = Rules.Code("ms-groceries")!;
        TaxPartRule part = Rules.Parts.Single(p => p.Id == "us-ms-groceries");

        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal("groceries", code.ProductKind);
        Assert.Equal("MS", code.Region);
        Assert.Equal(["us-ms-groceries"], code.Parts.Select(p => p.PartId));
        Assert.Equal("us-ms", part.AgencyId);
        Assert.Equal(5m, part.PercentOn(SaleDate));
        Assert.Equal(10.00m, Math.Round(200m * part.PercentOn(SaleDate)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    // MD page: "Tax Rates ... 6 percent" on the "sales and use tax"; NJ and MS name their tax as the pages do.
    [Fact]
    public void PartNames_FollowTheStatesWording()
    {
        Assert.Equal("Maryland sales and use tax", Rules.Parts.Single(p => p.Id == "us-md-state").Name);
        Assert.Equal("Mississippi sales tax", Rules.Parts.Single(p => p.Id == "us-ms-state").Name);
    }

    // MD due dates table: January is due February 20, the 1st quarter April 20, the 4th quarter and December January 20.
    [Theory]
    [InlineData("Monthly", "2027-01-31", "2027-02-20")]
    [InlineData("Quarterly", "2027-03-31", "2027-04-20")]
    [InlineData("Quarterly", "2027-06-30", "2027-07-20")]
    [InlineData("Quarterly", "2027-09-30", "2027-10-20")]
    [InlineData("Monthly", "2027-12-31", "2028-01-20")]
    [InlineData("Quarterly", "2027-12-31", "2028-01-20")]
    public void Maryland_DueThe20th(string frequency, string periodEnd, string due)
    {
        Assert.Equal(D(due), Due("us-md", F(frequency), D(periodEnd)));
    }

    // MA guide: due on or before the 30th day following the month, quarter or year. 31 March plus 30 days is April 30, 30 June plus 30 is July 30, 31 December plus 30 is January 30.
    [Theory]
    [InlineData("Monthly", "2027-03-31", "2027-04-30")]
    [InlineData("Quarterly", "2027-03-31", "2027-04-30")]
    [InlineData("Quarterly", "2027-06-30", "2027-07-30")]
    [InlineData("Yearly", "2027-12-31", "2028-01-30")]
    public void Massachusetts_DueThe30thDayAfter(string frequency, string periodEnd, string due)
    {
        Assert.Equal(D(due), Due("us-ma", F(frequency), D(periodEnd)));
    }

    // MI due dates: monthly the 20th of the following month; quarterly April 20, July 20, October 20, January 20; annual February 28 of the following year.
    [Theory]
    [InlineData("Monthly", "2027-01-31", "2027-02-20")]
    [InlineData("Quarterly", "2027-03-31", "2027-04-20")]
    [InlineData("Quarterly", "2027-06-30", "2027-07-20")]
    [InlineData("Quarterly", "2027-09-30", "2027-10-20")]
    [InlineData("Quarterly", "2027-12-31", "2028-01-20")]
    [InlineData("Yearly", "2027-12-31", "2028-02-28")]
    public void Michigan_Due(string frequency, string periodEnd, string due)
    {
        Assert.Equal(D(due), Due("us-mi", F(frequency), D(periodEnd)));
    }

    // MN due dates page: December 2026 (monthly and quarterly) January 20, 2027; annual 2026 February 5, 2027. Filing information: quarterly April 20, July 20, October 20, January 20; annual February 5.
    [Theory]
    [InlineData("Monthly", "2026-12-31", "2027-01-20")]
    [InlineData("Quarterly", "2026-12-31", "2027-01-20")]
    [InlineData("Yearly", "2026-12-31", "2027-02-05")]
    [InlineData("Quarterly", "2027-03-31", "2027-04-20")]
    [InlineData("Quarterly", "2027-06-30", "2027-07-20")]
    [InlineData("Quarterly", "2027-09-30", "2027-10-20")]
    [InlineData("Yearly", "2027-12-31", "2028-02-05")]
    public void Minnesota_Due(string frequency, string periodEnd, string due)
    {
        Assert.Equal(D(due), Due("us-mn", F(frequency), D(periodEnd)));
    }

    // MS reporting requirements: due on or before the 20th day following the end of the reporting period.
    [Theory]
    [InlineData("Monthly", "2027-03-31", "2027-04-20")]
    [InlineData("Quarterly", "2027-12-31", "2028-01-20")]
    [InlineData("Yearly", "2027-12-31", "2028-01-20")]
    public void Mississippi_DueThe20th(string frequency, string periodEnd, string due)
    {
        Assert.Equal(D(due), Due("us-ms", F(frequency), D(periodEnd)));
    }

    // MO filing FAQ: monthly on the last day of the following month; January through March due April 30; annual January 31 of the following year.
    [Theory]
    [InlineData("Monthly", "2027-01-31", "2027-02-28")]
    [InlineData("Monthly", "2027-03-31", "2027-04-30")]
    [InlineData("Quarterly", "2027-03-31", "2027-04-30")]
    [InlineData("Quarterly", "2027-12-31", "2028-01-31")]
    [InlineData("Yearly", "2027-12-31", "2028-01-31")]
    public void Missouri_DueTheLastDayOfTheNextMonth(string frequency, string periodEnd, string due)
    {
        Assert.Equal(D(due), Due("us-mo", F(frequency), D(periodEnd)));
    }

    // NE Reg-1-010.06: due the 20th day of the month following the close of the reporting period.
    [Theory]
    [InlineData("Monthly", "2027-04-30", "2027-05-20")]
    [InlineData("Quarterly", "2027-06-30", "2027-07-20")]
    [InlineData("Yearly", "2027-12-31", "2028-01-20")]
    public void Nebraska_DueThe20th(string frequency, string periodEnd, string due)
    {
        Assert.Equal(D(due), Due("us-ne", F(frequency), D(periodEnd)));
    }

    // NJ filing page: monthly vouchers February 20 for January and March 20 for February; ST-50 April 20, July 20, October 20 and January 20.
    [Theory]
    [InlineData("Monthly", "2027-01-31", "2027-02-20")]
    [InlineData("Monthly", "2027-02-28", "2027-03-20")]
    [InlineData("Quarterly", "2027-03-31", "2027-04-20")]
    [InlineData("Quarterly", "2027-06-30", "2027-07-20")]
    [InlineData("Quarterly", "2027-09-30", "2027-10-20")]
    [InlineData("Quarterly", "2027-12-31", "2028-01-20")]
    public void NewJersey_DueThe20th(string frequency, string periodEnd, string due)
    {
        Assert.Equal(D(due), Due("us-nj", F(frequency), D(periodEnd)));
    }

    // MD $100,000 or 200 transactions (current or previous calendar year). MA $100,000 in a calendar year. MI $100,000 or 200 in the previous calendar year. MN $100,000 or 200 in the prior 12 months.
    // MS $250,000 in the prior twelve months. MO $100,000 in a calendar year. NE $100,000 or 200, previous year or current calendar year. NJ $100,000 or 200, current or prior calendar year.
    [Theory]
    [InlineData("us-md", "MD", 100000, "calendarYear", "$100,000.00")]
    [InlineData("us-ma", "MA", 100000, "calendarYear", "$100,000.00")]
    [InlineData("us-mi", "MI", 100000, "calendarYear", "$100,000.00")]
    [InlineData("us-mn", "MN", 100000, "previous12Months", "$100,000.00")]
    [InlineData("us-ms", "MS", 250000, "previous12Months", "$250,000.00")]
    [InlineData("us-mo", "MO", 100000, "calendarYear", "$100,000.00")]
    [InlineData("us-ne", "NE", 100000, "calendarYear", "$100,000.00")]
    [InlineData("us-nj", "NJ", 100000, "calendarYear", "$100,000.00")]
    public void Thresholds(string agencyId, string region, int amount, string basis, string text)
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds, t => t.AgencyId == agencyId);

        Assert.Equal(region, threshold.Region);
        Assert.Equal(amount, threshold.Amount);
        Assert.Equal("USD", threshold.Currency);
        Assert.Equal(basis, threshold.Basis);
        Assert.Contains(text, threshold.Text);
    }

    // The transaction counts sit in the text only: MD, MI, MN, NE and NJ say 200.
    [Theory]
    [InlineData("us-md")]
    [InlineData("us-mi")]
    [InlineData("us-mn")]
    [InlineData("us-ne")]
    [InlineData("us-nj")]
    public void Thresholds_NameTheTransactionCount(string agencyId)
    {
        Assert.Contains("200", Rules.Thresholds.Single(t => t.AgencyId == agencyId).Text);
    }

    [Theory]
    [InlineData("Maryland", "us-md")]
    [InlineData("Massachusetts", "us-ma")]
    [InlineData("Michigan", "us-mi")]
    [InlineData("Minnesota", "us-mn")]
    [InlineData("Mississippi", "us-ms")]
    [InlineData("Missouri", "us-mo")]
    [InlineData("Nebraska", "us-ne")]
    [InlineData("New Jersey", "us-nj")]
    public void Place_HomeSale_IsOwedToTheStatesOwnAgency(string state, string agencyId)
    {
        CompanyData data = Company(state, agencyId);

        TaxChoice choice = Sale(data, AddCustomer(data, state));

        Assert.Equal("US:" + Rules.Agency(agencyId)!.Region!.ToLowerInvariant(), choice.CodeId);
        Assert.Equal(agencyId, choice.OwedToAgencyId);
        Assert.False(choice.Unregistered);
    }

    [Fact]
    public void Place_SaleIntoMarylandFromTexas_IsUnregisteredUntilTheBusinessRegisters()
    {
        CompanyData data = Company("Texas", "us-tx");

        TaxChoice choice = Sale(data, AddCustomer(data, "Maryland"));

        Assert.Equal("MD", choice.Place.Region);
        Assert.True(choice.Unregistered);
    }
}
