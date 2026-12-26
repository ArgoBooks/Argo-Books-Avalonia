using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

// Georgia, Hawaii, Idaho, Illinois, Indiana, Iowa, Kansas, Kentucky, Louisiana and Maine. Every expected value is read from the official pages saved under Sales tax sources\US\{ST}\.
public class UsStatesBRulesTests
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

    // Each state's own department, in the state's own region, in dollars.
    [Theory]
    [InlineData("us-ga", "GA", "Georgia Department of Revenue")]
    [InlineData("us-hi", "HI", "Hawaii Department of Taxation")]
    [InlineData("us-id", "ID", "Idaho State Tax Commission")]
    [InlineData("us-il", "IL", "Illinois Department of Revenue")]
    [InlineData("us-in", "IN", "Indiana Department of Revenue")]
    [InlineData("us-ia", "IA", "Iowa Department of Revenue")]
    [InlineData("us-ks", "KS", "Kansas Department of Revenue")]
    [InlineData("us-ky", "KY", "Kentucky Department of Revenue")]
    [InlineData("us-la", "LA", "Louisiana Department of Revenue")]
    [InlineData("us-me", "ME", "Maine Revenue Services")]
    public void Agency_IsTheStatesOwn(string agencyId, string region, string name)
    {
        TaxAgencyRule agency = Rules.Agency(agencyId)!;

        Assert.Equal(region, agency.Region);
        Assert.Equal(name, agency.Name);
        Assert.Equal("USD", agency.Currency);
        Assert.False(agency.Optional);
        Assert.Equal(SalesTaxFrequency.Monthly, agency.DefaultFrequency);
    }

    // GA due dates page and File & Pay: monthly, quarterly or annual, due the 20th. HI GET page: semiannual, quarterly or monthly (the annual G-49 only reconciles).
    // ID Filing and Paying: monthly, quarterly, semiannual or annual. IL 35 ILCS 120/3: monthly, quarter annual, annual. IN filing deadlines: monthly and annual ST-103.
    // IA permit changes: monthly or annual. KS Pub. KS-1510 filing frequency chart: annual, quarterly, monthly. KY KRS 139.540: monthly (quarterly and annual dates are not published).
    // LA general page: calendar month or quarter. ME rates and due dates page: monthly, quarterly, semi-annual, annual.
    [Theory]
    [InlineData("us-ga", "Monthly,Quarterly,Yearly")]
    [InlineData("us-hi", "Monthly,Quarterly,HalfYearly")]
    [InlineData("us-id", "Monthly,Quarterly,HalfYearly,Yearly")]
    [InlineData("us-il", "Monthly,Quarterly,Yearly")]
    [InlineData("us-in", "Monthly,Yearly")]
    [InlineData("us-ia", "Monthly,Yearly")]
    [InlineData("us-ks", "Monthly,Quarterly,Yearly")]
    [InlineData("us-ky", "Monthly")]
    [InlineData("us-la", "Monthly,Quarterly")]
    [InlineData("us-me", "Monthly,Quarterly,HalfYearly,Yearly")]
    public void Frequencies(string agencyId, string expected)
    {
        TaxAgencyRule agency = Rules.Agency(agencyId)!;

        Assert.Equal(expected.Split(',').Select(F), agency.Frequencies);
        Assert.All(agency.Frequencies, f => Assert.NotNull(Due(agencyId, f, new DateTime(2027, 12, 31))));
    }

    // IL 86 IAC 130.401: receipts basis is the preferred method and gross sales basis is allowed. IN business FAQ: cash method, accrual only with accrual income tax. KS Pub. KS-1510: cash basis and accrual basis retailers.
    // ID stfiling: "Sales tax is due on the accrual method". GA, HI, IA, KY, LA and ME pages state no cash basis.
    [Theory]
    [InlineData("us-ga", false)]
    [InlineData("us-hi", false)]
    [InlineData("us-id", false)]
    [InlineData("us-il", true)]
    [InlineData("us-in", true)]
    [InlineData("us-ia", false)]
    [InlineData("us-ks", true)]
    [InlineData("us-ky", false)]
    [InlineData("us-la", false)]
    [InlineData("us-me", false)]
    public void CashBasis_OnlyWhereTheStateSaysSo(string agencyId, bool cashAllowed)
    {
        TaxAgencyRule agency = Rules.Agency(agencyId)!;

        Assert.Equal(cashAllowed ? ["regular", "cash-allowed"] : ["regular"], agency.FilingMethods);
    }

    // Rates: GA rate chart (4%, 2018-10-01), IN business FAQ (6% to March 2008, so 7% from April 2008), KS Pub. KS-1510 (6.50% since 2015, July 1, 2015), LA R-1002 (8/25) (4.45% from 07/01/2018, 5% from 01/01/2025), ME rates page (5.5% from 10/01/2013).
    [Theory]
    [InlineData("us-ga-state", "2018-09-30", null)]
    [InlineData("us-ga-state", "2018-10-01", "4")]
    [InlineData("us-in-state", "2008-03-31", null)]
    [InlineData("us-in-state", "2008-04-01", "7")]
    [InlineData("us-ks-state", "2015-06-30", null)]
    [InlineData("us-ks-state", "2015-07-01", "6.5")]
    [InlineData("us-la-state", "2018-06-30", null)]
    [InlineData("us-la-state", "2018-07-01", "4.45")]
    [InlineData("us-la-state", "2024-12-31", "4.45")]
    [InlineData("us-la-state", "2025-01-01", "5")]
    [InlineData("us-la-state", "2029-12-31", "5")]
    [InlineData("us-me-state", "2013-09-30", null)]
    [InlineData("us-me-state", "2013-10-01", "5.5")]
    [InlineData("us-me-state", "2019-10-01", "5.5")]
    public void RateChanges_DayBeforeAndDayOf(string partId, string date, string? percent)
    {
        decimal? expected = percent == null ? null : decimal.Parse(percent, CultureInfo.InvariantCulture);

        Assert.Equal(expected, Rules.Parts.Single(p => p.Id == partId).PercentOn(D(date)));
    }

    // HI FAQ (4% GET) and county surcharge page (0.5% in every county to 2030), ID online guide (6%), IL 35 ILCS 120/2-10 (6.25%), IA guide (6%), KY sales and use tax page (6%, no local tax).
    // Tax on a 200.00 sale by hand: 200 x 4.712% (Hawaii's GET and county surcharge passed on) = 9.42, x 4% = 8.00, x 6% = 12.00, x 6.25% = 12.50, x 7% = 14.00, x 6.5% = 13.00, x 5% = 10.00, x 5.5% = 11.00.
    [Theory]
    [InlineData("ga", "us-ga", "us-ga-state", "4", "8.00")]
    [InlineData("hi", "us-hi", "us-hi-passon", "4.712", "9.42")]
    [InlineData("id", "us-id", "us-id-state", "6", "12.00")]
    [InlineData("il", "us-il", "us-il-state", "6.25", "12.50")]
    [InlineData("in", "us-in", "us-in-state", "7", "14.00")]
    [InlineData("ia", "us-ia", "us-ia-state", "6", "12.00")]
    [InlineData("ks", "us-ks", "us-ks-state", "6.5", "13.00")]
    [InlineData("ky", "us-ky", "us-ky-state", "6", "12.00")]
    [InlineData("la", "us-la-remote", "us-la-state", "5", "10.00")]
    [InlineData("me", "us-me", "us-me-state", "5.5", "11.00")]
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
    [InlineData("ga", "Georgia 4%")]
    [InlineData("hi", "Hawaii 4.712%")]
    [InlineData("la", "Louisiana 5%")]
    [InlineData("me", "Maine 5.5%")]
    public void CodeNames_ShowTheRate(string codeId, string expected)
    {
        ResolvedTaxCode resolved = new TaxCodeCatalog(new CompanyData(), SalesTaxTestRules.Service("US")).Resolve("US:" + codeId, SaleDate)!;

        Assert.Equal(expected, resolved.Name);
    }

    // HI Tax Facts 37-1 and the GET page: a tax on the business's gross income, which it may pass on to customers.
    [Fact]
    public void Hawaii_PartIsNamedForTheGeneralExciseTax()
    {
        Assert.Equal("Hawaii general excise tax", Rules.Parts.Single(p => p.Id == "us-hi-state").Name);
    }

    // GA due dates page, 2027 table: March and the first quarter are due 4/20/2027, June 7/20/2027, September 10/20/2027, December, the fourth quarter and the 2027 annual return 1/20/2028.
    [Theory]
    [InlineData("Monthly", "2027-03-31", "2027-04-20")]
    [InlineData("Quarterly", "2027-03-31", "2027-04-20")]
    [InlineData("Monthly", "2027-06-30", "2027-07-20")]
    [InlineData("Monthly", "2027-09-30", "2027-10-20")]
    [InlineData("Quarterly", "2027-12-31", "2028-01-20")]
    [InlineData("Yearly", "2027-12-31", "2028-01-20")]
    public void Georgia_DueThe20th(string frequency, string periodEnd, string due)
    {
        Assert.Equal(D(due), Due("us-ga", F(frequency), D(periodEnd)));
    }

    // HI FAQ: January is due February 20th, a quarter ending March is due April 20th, a semi-annual period ending June is due July 20th.
    [Theory]
    [InlineData("Monthly", "2027-01-31", "2027-02-20")]
    [InlineData("Quarterly", "2027-03-31", "2027-04-20")]
    [InlineData("HalfYearly", "2027-06-30", "2027-07-20")]
    [InlineData("HalfYearly", "2027-12-31", "2028-01-20")]
    public void Hawaii_DueThe20th(string frequency, string periodEnd, string due)
    {
        Assert.Equal(D(due), Due("us-hi", F(frequency), D(periodEnd)));
    }

    // ID Filing and Paying: July is due August 20, quarterly within 20 days after the quarter ends (Mar 31 + 20 = Apr 20), semiannual July 20 and January 20, annual January 20.
    [Theory]
    [InlineData("Monthly", "2027-07-31", "2027-08-20")]
    [InlineData("Quarterly", "2027-03-31", "2027-04-20")]
    [InlineData("Quarterly", "2027-12-31", "2028-01-20")]
    [InlineData("HalfYearly", "2027-06-30", "2027-07-20")]
    [InlineData("HalfYearly", "2027-12-31", "2028-01-20")]
    [InlineData("Yearly", "2027-12-31", "2028-01-20")]
    public void Idaho_DueThe20th(string frequency, string periodEnd, string due)
    {
        Assert.Equal(D(due), Due("us-id", F(frequency), D(periodEnd)));
    }

    // IL 35 ILCS 120/3: monthly by the 20th; quarter annual returns due April 20, July 20, October 20 and January 20 of the next year; annual returns due January 20 of the next year.
    [Theory]
    [InlineData("Monthly", "2027-05-31", "2027-06-20")]
    [InlineData("Quarterly", "2027-03-31", "2027-04-20")]
    [InlineData("Quarterly", "2027-06-30", "2027-07-20")]
    [InlineData("Quarterly", "2027-09-30", "2027-10-20")]
    [InlineData("Quarterly", "2027-12-31", "2028-01-20")]
    [InlineData("Yearly", "2027-12-31", "2028-01-20")]
    public void Illinois_DueThe20th(string frequency, string periodEnd, string due)
    {
        Assert.Equal(D(due), Due("us-il", F(frequency), D(periodEnd)));
    }

    // IN filing deadlines: early filers (average monthly tax of $1,000 or more) file the 20th ("Monthly Trust Tax Returns for January" Feb. 20); annual ST-103 returns are due Jan. 31.
    [Theory]
    [InlineData("Monthly", "2027-01-31", "2027-02-20")]
    [InlineData("Monthly", "2027-12-31", "2028-01-20")]
    [InlineData("Yearly", "2027-12-31", "2028-01-31")]
    public void Indiana_Due(string frequency, string periodEnd, string due)
    {
        Assert.Equal(D(due), Due("us-in", F(frequency), D(periodEnd)));
    }

    // IA permit changes page: the July 2022 return is due August 31, 2022 (the end of the next month); annual returns are due January 31 of the following year.
    [Theory]
    [InlineData("Monthly", "2022-07-31", "2022-08-31")]
    [InlineData("Monthly", "2027-01-31", "2027-02-28")]
    [InlineData("Yearly", "2022-12-31", "2023-01-31")]
    public void Iowa_Due(string frequency, string periodEnd, string due)
    {
        Assert.Equal(D(due), Due("us-ia", F(frequency), D(periodEnd)));
    }

    // KS Pub. KS-1510 filing frequency chart: monthly on the 25th of the following month (a March return is due April 25), quarterly April 25, July 25, October 25 and January 25, annual January 25.
    [Theory]
    [InlineData("Monthly", "2027-03-31", "2027-04-25")]
    [InlineData("Quarterly", "2027-03-31", "2027-04-25")]
    [InlineData("Quarterly", "2027-06-30", "2027-07-25")]
    [InlineData("Quarterly", "2027-09-30", "2027-10-25")]
    [InlineData("Quarterly", "2027-12-31", "2028-01-25")]
    [InlineData("Yearly", "2027-12-31", "2028-01-25")]
    public void Kansas_DueThe25th(string frequency, string periodEnd, string due)
    {
        Assert.Equal(D(due), Due("us-ks", F(frequency), D(periodEnd)));
    }

    // KY retail packet question 3 and KRS 139.540: the July return is due August 20th.
    [Fact]
    public void Kentucky_MonthlyDueThe20th()
    {
        Assert.Equal(D("2027-08-20"), Due("us-ky", SalesTaxFrequency.Monthly, D("2027-07-31")));
    }

    // LA general sales and use tax page: due on or before the 20th of the month following the calendar month or calendar quarter.
    [Theory]
    [InlineData("Monthly", "2027-01-31", "2027-02-20")]
    [InlineData("Quarterly", "2027-03-31", "2027-04-20")]
    [InlineData("Quarterly", "2027-12-31", "2028-01-20")]
    public void Louisiana_DueThe20th(string frequency, string periodEnd, string due)
    {
        Assert.Equal(D(due), Due("us-la", F(frequency), D(periodEnd)));
    }

    // ME rates and due dates page, due dates table: returns are due no later than the 15th; January activity monthly February, quarterly (January to March) April, semi-annual (January to June) July, annual January.
    [Theory]
    [InlineData("Monthly", "2027-01-31", "2027-02-15")]
    [InlineData("Monthly", "2027-12-31", "2028-01-15")]
    [InlineData("Quarterly", "2027-03-31", "2027-04-15")]
    [InlineData("Quarterly", "2027-06-30", "2027-07-15")]
    [InlineData("Quarterly", "2027-09-30", "2027-10-15")]
    [InlineData("Quarterly", "2027-12-31", "2028-01-15")]
    [InlineData("HalfYearly", "2027-06-30", "2027-07-15")]
    [InlineData("HalfYearly", "2027-12-31", "2028-01-15")]
    [InlineData("Yearly", "2027-12-31", "2028-01-15")]
    public void Maine_DueThe15th(string frequency, string periodEnd, string due)
    {
        Assert.Equal(D(due), Due("us-me", F(frequency), D(periodEnd)));
    }

    // GA: over 200 transactions or $100,000 last calendar year. HI: $100,000 or 200 transactions, current or preceding calendar year. ID Code 63-3611(h): over $100,000, previous or current calendar year.
    // IL 35 ILCS 105/2 (9.1): $100,000 in the preceding 12 months from January 1, 2026. IN remote sellers page: $100,000 in the previous or current calendar year (200-transaction test ended January 1, 2024).
    // IA remote sellers page: $100,000. KS Pub. KS-1510: $100,000. KY HB 487: 200 sales or $100,000. LA remote sellers FAQ: over $100,000 or 200 transactions. ME 36 MRS 1754-B: over $100,000 in the previous or current calendar year.
    [Theory]
    [InlineData("us-ga", "GA", "calendarYear")]
    [InlineData("us-hi", "HI", "calendarYear")]
    [InlineData("us-id", "ID", "calendarYear")]
    [InlineData("us-il", "IL", "previous12Months")]
    [InlineData("us-in", "IN", "calendarYear")]
    [InlineData("us-ia", "IA", "calendarYear")]
    [InlineData("us-ks", "KS", "calendarYear")]
    [InlineData("us-ky", "KY", "calendarYear")]
    [InlineData("us-la-remote", "LA", "calendarYear")]
    [InlineData("us-me", "ME", "calendarYear")]
    public void Thresholds_AreOneHundredThousandDollars(string agencyId, string region, string basis)
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds, t => t.AgencyId == agencyId);

        Assert.Equal(region, threshold.Region);
        Assert.Equal(100000m, threshold.Amount);
        Assert.Equal("USD", threshold.Currency);
        Assert.Equal(basis, threshold.Basis);
        Assert.Contains("$100,000.00", threshold.Text);
    }

    // The transaction counts sit in the text only: GA 200, HI 200, KY 200, LA 200.
    [Theory]
    [InlineData("us-ga")]
    [InlineData("us-hi")]
    [InlineData("us-ky")]
    [InlineData("us-la-remote")]
    public void Thresholds_NameTheTransactionCount(string agencyId)
    {
        Assert.Contains("200", Rules.Thresholds.Single(t => t.AgencyId == agencyId).Text);
    }

    [Theory]
    [InlineData("Georgia", "us-ga")]
    [InlineData("Hawaii", "us-hi")]
    [InlineData("Idaho", "us-id")]
    [InlineData("Illinois", "us-il")]
    [InlineData("Indiana", "us-in")]
    [InlineData("Iowa", "us-ia")]
    [InlineData("Kansas", "us-ks")]
    [InlineData("Kentucky", "us-ky")]
    [InlineData("Maine", "us-me")]
    public void Place_HomeSale_IsOwedToTheStatesOwnAgency(string state, string agencyId)
    {
        CompanyData data = Company(state, agencyId);

        TaxChoice choice = Sale(data, AddCustomer(data, state));

        Assert.Equal("US:" + Rules.Agency(agencyId)!.Region!.ToLowerInvariant(), choice.CodeId);
        Assert.Equal(agencyId, choice.OwedToAgencyId);
        Assert.False(choice.Unregistered);
    }

    // The R.S. 47:337.18 remote sellers commission files state tax on remote sales, so a Louisiana business owes LDR and a business elsewhere owes the commission.
    [Fact]
    public void Louisiana_HomeBusinessOwesLdr()
    {
        CompanyData data = Company("Louisiana", "us-la");

        TaxChoice choice = Sale(data, AddCustomer(data, "Louisiana"));

        Assert.Equal("US:la", choice.CodeId);
        Assert.Equal("us-la", choice.OwedToAgencyId);
    }

    [Fact]
    public void Louisiana_BusinessElsewhereOwesTheRemoteSellersCommission()
    {
        CompanyData data = Company("Texas", "us-la-remote");

        TaxChoice choice = Sale(data, AddCustomer(data, "Louisiana"));

        Assert.Equal("US:la", choice.CodeId);
        Assert.Equal("us-la-remote", choice.OwedToAgencyId);
    }

    [Fact]
    public void Place_SaleIntoGeorgiaFromTexas_IsUnregisteredUntilTheBusinessRegisters()
    {
        CompanyData data = Company("Texas", "us-tx");

        TaxChoice choice = Sale(data, AddCustomer(data, "Georgia"));

        Assert.Equal("GA", choice.Place.Region);
        Assert.True(choice.Unregistered);
    }
}
