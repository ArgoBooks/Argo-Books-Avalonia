using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class UsRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 3, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("US");

    private static readonly string[] LocalAgencies = ["us-ak-arsstc", "us-al-local", "us-co-home-rule", "us-la-local", "us-la-remote"];

    private static DateTime? Due(string agencyId, SalesTaxFrequency frequency, DateTime periodEnd) =>
        SalesTaxDueDates.For(Rules, agencyId, periodEnd, frequency);

    private static CompanyData Company(string country, string region, params TaxRegistration[] registrations)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = country;
        data.Settings.Company.ProvinceState = region;
        data.Settings.Company.SalesTaxRegistrations.AddRange(registrations);
        return data;
    }

    private static TaxRegistration Registration(string country, string agencyId) =>
        new() { Id = Guid.NewGuid().ToString("N"), Country = country, AgencyId = agencyId, IsHome = true };

    private static string AddCustomer(CompanyData data, string country, string state, string? taxNumber = null)
    {
        var customer = new Customer
        {
            Id = "cus-" + (data.Customers.Count + 1),
            Address = new Address { Country = country, State = state },
            TaxNumber = taxNumber
        };
        data.Customers.Add(customer);
        return customer.Id;
    }

    private static TaxChoice Sale(CompanyData data, string customerId, bool isService, params string[] files)
    {
        SalesTaxRulesService rules = SalesTaxTestRules.Service(files);
        var chooser = new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules);
        return chooser.ForSale(new SaleContext(SaleDate, customerId, null, isService));
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }

    [Fact]
    public void Basics_UsDollarsAndPricesBeforeTax()
    {
        // RCW 82.08.050(9)(a): a quoted selling price is presumed not to include the tax.
        Assert.Equal("USD", Rules.Currency);
        Assert.False(Rules.PricesIncludeTax);
        Assert.Equal(new DateTime(2026, 12, 21), Rules.CheckedOn);
        Assert.Equal(new DateTime(2027, 12, 21), Rules.ReviewBy);
    }

    [Fact]
    public void PlaceOfSupply_GoodsAndServicesAreTaxedWhereTheCustomerReceivesThem()
    {
        // Colorado Sales Tax Guide May 2026 PDF p.4 and RCW 82.32.730(1)(b): sourced to where the purchaser receives the property or service.
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Services);
        Assert.Empty(Rules.PlaceOfSupply.Exceptions);
    }

    [Fact]
    public void Export_IsOutsideSalesTax()
    {
        // US Constitution Art. I s.10 cl.2 and WAC 458-20-193C(4)(b), (6): no state tax on exports.
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);
        TaxCodeRule export = Rules.Code("export")!;
        Assert.Equal(TaxTreatment.OutOfScope, export.Treatment);
        Assert.Empty(export.Parts);
        Assert.Null(export.Region);
        Assert.False(export.ForPurchases);
    }

    [Fact]
    public void UseTax_IsLeftToTheOwnersOwnCodes()
    {
        // Wayfair slip op. p.2: a buyer owes use tax at the state's own rate when the seller does not collect, so by ruling the files carry no use-tax code and the owner records it with a combined code.
        Assert.Null(Rules.PlaceOfSupply.ImportedServicesCode);
        Assert.Null(Rules.PlaceOfSupply.BusinessServicesAbroadCode);
        Assert.DoesNotContain(Rules.Codes, c => c.Treatment == TaxTreatment.ReverseCharge);
    }

    [Fact]
    public void ExemptCode_ForSalesForResale()
    {
        // Colorado Sales Tax Guide May 2026 PDF p.3: wholesale sales, for resale, are not subject to sales tax.
        TaxCodeRule exempt = Rules.Code("exempt")!;
        Assert.Equal(TaxTreatment.Exempt, exempt.Treatment);
        Assert.Empty(exempt.Parts);
        Assert.True(exempt.ForSales);
        Assert.True(exempt.ForPurchases);
    }

    [Fact]
    public void ForeignSellers_OweTheStateTax()
    {
        // South Dakota v. Wayfair (2018), slip op. p.22-23: a state may require sellers with no physical presence to collect.
        ForeignSellerRule foreign = Rules.ForeignSellers!;
        Assert.Equal(ForeignSellerRule.Owed, foreign.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.Owed, foreign.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.Owed, foreign.ServicesToBusinesses);
    }

    [Fact]
    public void FilingMethods_RegularByDefault_CashBasisWhereTheStateAllowsIt()
    {
        // WAC 458-20-199(2): a seller whose books are kept on cash receipts may report on that basis.
        FilingMethodRule regular = Rules.FilingMethods.Single(m => m.Id == "regular");
        Assert.True(regular.IsDefault);
        Assert.Equal(FilingMethodKind.Regular, regular.Kind);
        Assert.False(regular.CashBasisAllowed);

        FilingMethodRule cash = Rules.FilingMethods.Single(m => m.Id == "cash-allowed");
        Assert.False(cash.IsDefault);
        Assert.Equal(FilingMethodKind.Regular, cash.Kind);
        Assert.True(cash.CashBasisAllowed);
    }

    [Theory]
    [InlineData("us-ak-arsstc", "AK")]
    [InlineData("us-al-local", "AL")]
    [InlineData("us-co-home-rule", "CO")]
    [InlineData("us-la-local", "LA")]
    [InlineData("us-la-remote", "LA")]
    public void LocalAgencies_AreOptionalAndInDollars(string agencyId, string region)
    {
        TaxAgencyRule agency = Rules.Agency(agencyId)!;
        Assert.True(agency.Optional);
        Assert.Equal("USD", agency.Currency);
        // Each agency collects for one state (Alaska ARSSTC, Alabama ONE SPOT, Colorado home-rule cities, Louisiana parishes and remote-seller commission), so it carries that state's region.
        Assert.Equal(region, agency.Region);
        Assert.Equal(["regular"], agency.FilingMethods);
    }

    [Fact]
    public void Arsstc_DueLastDayOfTheNextMonth()
    {
        // ARSSTC FAQs for Sellers: monthly by default, quarterly or annual on request; due the last day of the month after the period ("March is due by April 30").
        TaxAgencyRule arsstc = Rules.Agency("us-ak-arsstc")!;
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.Yearly], arsstc.Frequencies);
        Assert.Equal(SalesTaxFrequency.Monthly, arsstc.DefaultFrequency);

        Assert.Equal(new DateTime(2027, 2, 28), Due("us-ak-arsstc", SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 4, 30), Due("us-ak-arsstc", SalesTaxFrequency.Monthly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 4, 30), Due("us-ak-arsstc", SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2028, 1, 31), Due("us-ak-arsstc", SalesTaxFrequency.Yearly, new DateTime(2027, 12, 31)));
    }

    [Fact]
    public void AlabamaLocal_DueThe20thOfTheNextMonth()
    {
        // ALDOR Due Date Calendar: Local City and County Tax monthly, quarterly, semiannual or annual, due the 20th of the month after the period.
        TaxAgencyRule local = Rules.Agency("us-al-local")!;
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.HalfYearly, SalesTaxFrequency.Yearly], local.Frequencies);
        Assert.Equal(SalesTaxFrequency.Monthly, local.DefaultFrequency);

        Assert.Equal(new DateTime(2027, 2, 20), Due("us-al-local", SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 4, 20), Due("us-al-local", SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 7, 20), Due("us-al-local", SalesTaxFrequency.HalfYearly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2028, 1, 20), Due("us-al-local", SalesTaxFrequency.HalfYearly, new DateTime(2027, 12, 31)));
        Assert.Equal(new DateTime(2028, 1, 20), Due("us-al-local", SalesTaxFrequency.Yearly, new DateTime(2027, 12, 31)));
    }

    [Fact]
    public void LouisianaParish_DueThe20thOfTheNextMonth()
    {
        // La. R.S. 47:337.18(A)(1)(a) and (b)(i): monthly, or quarterly under $30 a month, due the 20th of the month after the period.
        TaxAgencyRule parish = Rules.Agency("us-la-local")!;
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly], parish.Frequencies);
        Assert.Equal(SalesTaxFrequency.Monthly, parish.DefaultFrequency);

        Assert.Equal(new DateTime(2027, 2, 20), Due("us-la-local", SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 4, 20), Due("us-la-local", SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2028, 1, 20), Due("us-la-local", SalesTaxFrequency.Quarterly, new DateTime(2027, 12, 31)));
    }

    [Fact]
    public void LouisianaRemoteSellers_DueThe20thOfTheNextMonth()
    {
        // Louisiana Sales and Use Tax Commission for Remote Sellers FAQ: the return is due the 20th of the month after the calendar month.
        TaxAgencyRule remote = Rules.Agency("us-la-remote")!;
        Assert.Equal([SalesTaxFrequency.Monthly], remote.Frequencies);

        Assert.Equal(new DateTime(2027, 3, 20), Due("us-la-remote", SalesTaxFrequency.Monthly, new DateTime(2027, 2, 28)));
        Assert.Equal(new DateTime(2028, 1, 20), Due("us-la-remote", SalesTaxFrequency.Monthly, new DateTime(2027, 12, 31)));
    }

    [Fact]
    public void ColoradoHomeRule_EachCitySetsItsOwnDueDate()
    {
        // Colorado SUTS jurisdictions page: home-rule cities collect their own tax and are contacted directly, so no due date is given.
        TaxAgencyRule homeRule = Rules.Agency("us-co-home-rule")!;
        Assert.Empty(homeRule.Frequencies);
        Assert.Empty(homeRule.Due);
        Assert.Null(Due("us-co-home-rule", SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
    }

    [Fact]
    public void StateFiles_FollowTheSharedShape()
    {
        // IRS Pub. 334 (2025) PDF p.40: sales tax paid on a purchase is part of its cost, so no US part is claimable.
        Assert.All(Rules.Parts, p => Assert.Equal(0m, p.ClaimableShare));
        Assert.All(Rules.Codes.Where(c => c.Parts.Count > 0), c => Assert.NotNull(c.Region));
        Assert.All(Rules.Agencies.Where(a => !LocalAgencies.Contains(a.Id)), a => Assert.Equal("us-" + a.Region?.ToLowerInvariant(), a.Id));
    }

    [Fact]
    public void Place_HomeSale_IsTheHomeState()
    {
        CompanyData data = Company("United States", "Texas", Registration("US", "us-tx"));
        string customer = AddCustomer(data, "United States", "Texas");

        TaxChoice choice = Sale(data, customer, false, "US");

        Assert.Equal("US", choice.Place.Country);
        Assert.Equal("TX", choice.Place.Region);
    }

    [Fact]
    public void Place_SaleToAnotherState_IsThatStateAndUnregisteredThere()
    {
        CompanyData data = Company("United States", "Texas", Registration("US", "us-tx"));
        string customer = AddCustomer(data, "United States", "California");

        TaxChoice choice = Sale(data, customer, false, "US");

        Assert.Equal("US", choice.Place.Country);
        Assert.Equal("CA", choice.Place.Region);
        Assert.Equal("US:none", choice.CodeId);
        Assert.True(choice.Unregistered);
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, null)]
    [InlineData(true, "123456789RT0001")]
    public void Place_CustomerAbroad_IsAnExportFromHome(bool isService, string? taxNumber)
    {
        CompanyData data = Company("United States", "Texas", Registration("US", "us-tx"));
        string customer = AddCustomer(data, "Canada", "Ontario", taxNumber);

        TaxChoice choice = Sale(data, customer, isService, "US");

        Assert.Equal("US:export", choice.CodeId);
        Assert.Equal("US", choice.Place.Country);
        Assert.Equal("TX", choice.Place.Region);
        Assert.False(choice.Unregistered);
    }

    [Fact]
    public void Place_ForeignSellerToATexasConsumer_IsOwedInTexas()
    {
        CompanyData data = Company("Canada", "Ontario", Registration("CA", "ca-cra"));
        string customer = AddCustomer(data, "United States", "Texas");

        TaxChoice choice = Sale(data, customer, false, "US", "CA");

        Assert.Equal("US", choice.Place.Country);
        Assert.Equal("TX", choice.Place.Region);
        Assert.True(choice.Unregistered);
    }
}
