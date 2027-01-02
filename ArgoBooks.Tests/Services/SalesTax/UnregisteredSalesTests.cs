using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax;

public class UnregisteredSalesTests
{
    private static readonly SalesTaxRulesService Rules = SalesTaxTestRules.Service("CA");

    // Canada's thresholds count the last 12 months, which for 2027 seen at its end is the calendar year.
    private static readonly DateTime YearEnd = new(2027, 12, 31);

    private static TaxRegistration Registration(string country, string agencyId) =>
        new() { Id = Guid.NewGuid().ToString("N"), Country = country, AgencyId = agencyId, IsHome = true };

    private static CompanyData Company(string country, string? province, string currency, params TaxRegistration[] registrations)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = country;
        data.Settings.Company.ProvinceState = province;
        data.Settings.Localization.Currency = currency;
        data.Settings.Company.SalesTaxRegistrations.AddRange(registrations);
        return data;
    }

    private static Revenue Sale(CompanyData data, string codeId, decimal amount, string currency, string country, string? region = null,
        DateTime? date = null)
    {
        var sale = new Revenue
        {
            Id = "REV-" + (data.Revenues.Count + 1), Date = date ?? new DateTime(2027, 3, 1), OriginalCurrency = currency,
            Total = amount, TotalUSD = amount, TaxCodeId = codeId,
            SupplyPlace = new SupplyPlace { Country = country, Region = region }
        };
        data.Revenues.Add(sale);
        return sale;
    }

    [Fact]
    public void SalesToAMemberCountry_ListedAgainstTheBlocThreshold()
    {
        CompanyData data = Company("Zedland", null, "EUR", Registration("ZZ", "zz-tax"));
        Sale(data, "ZZ:none", 6000.00m, "EUR", "ZY");
        Sale(data, "ZZ:none", 6000.00m, "EUR", "ZY");

        UnregisteredPlace place = Assert.Single(UnregisteredSales.ByPlace(data, 2027, Rules));

        Assert.Equal("ZY", place.Country);
        Assert.Null(place.Region);
        Assert.Equal(12000.00m, place.Total);
        Assert.Equal("EUR", place.Currency);
        Assert.Equal(10000m, place.Threshold);
    }

    // DOC 56 1593 art. 24: Belgium's franchise is EUR 25,000 to 2026 and EUR 26,000 for 2027.
    [Theory]
    [InlineData(2026, 25000)]
    [InlineData(2027, 26000)]
    public void Threshold_IsTheAmountForTheYearShown(int year, int expected)
    {
        SalesTaxRulesService rules = SalesTaxTestRules.Service("CA", "BE", "EU");
        CompanyData data = Company("Canada", "ON", "CAD", Registration("CA", "ca-cra"));
        Sale(data, "CA:none", 1000.00m, "CAD", "BE", date: new DateTime(year, 6, 1));

        UnregisteredPlace place = Assert.Single(UnregisteredSales.ByPlace(data, year, rules, new DateTime(year, 12, 31)));

        Assert.Equal("BE", place.Country);
        Assert.Equal((decimal)expected, place.Threshold);
    }

    [Fact]
    public void SalesInAnotherYear_NotCounted()
    {
        CompanyData data = Company("Zedland", null, "EUR", Registration("ZZ", "zz-tax"));
        Sale(data, "ZZ:none", 6000.00m, "EUR", "ZY");

        Assert.Empty(UnregisteredSales.ByPlace(data, 2026, Rules));
    }

    [Fact]
    public void QuebecCompany_NoCraLineForItsOwnCountry()
    {
        CompanyData data = Company("Canada", "QC", "CAD", Registration("CA", "ca-rq"));
        Sale(data, "CA:gst", 500.00m, "CAD", "CA", "ON");
        Sale(data, "CA:gst-qst", 500.00m, "CAD", "CA", "QC");

        Assert.Empty(UnregisteredSales.ByPlace(data, 2027, Rules, YearEnd));
    }

    [Fact]
    public void QuebecCompany_SalesToBritishColumbia_ListedAgainstBcThreshold()
    {
        CompanyData data = Company("Canada", "QC", "CAD", Registration("CA", "ca-rq"));
        Sale(data, "CA:gst", 500.00m, "CAD", "CA", "BC");

        UnregisteredPlace place = Assert.Single(UnregisteredSales.ByPlace(data, 2027, Rules, YearEnd));

        Assert.Equal("BC", place.Region);
        Assert.Equal("British Columbia", place.Name);
        Assert.Equal(500.00m, place.Total);
        Assert.Equal(10000m, place.Threshold);
    }

    [Fact]
    public void OntarioCompany_SalesToQuebec_ListedAgainstQstThreshold()
    {
        CompanyData data = Company("Canada", "ON", "CAD", Registration("CA", "ca-cra"));
        Sale(data, "CA:gst", 500.00m, "CAD", "CA", "QC");
        Sale(data, "CA:hst-on", 500.00m, "CAD", "CA", "ON");

        UnregisteredPlace place = Assert.Single(UnregisteredSales.ByPlace(data, 2027, Rules, YearEnd));

        Assert.Equal("QC", place.Region);
        Assert.Equal(30000m, place.Threshold);
        Assert.Equal("CAD", place.Currency);
    }

    [Fact]
    public void SalesToTwoMemberCountries_CountTogetherAgainstTheBlocThreshold()
    {
        SalesTaxRules xland = SalesTaxTestRules.Fixture("ZY");
        xland.Country = "ZX";
        xland.Name = "Xland";
        string cache = Path.Combine(Path.GetTempPath(), "argo-sales-tax-" + Guid.NewGuid().ToString("N"));
        var rules = new SalesTaxRulesService(new UsCachePlatformService(cache),
            new[] { "ZZ", "ZY", "ZB" }.Select(SalesTaxTestRules.Fixture).Append(xland), builtIn: false);
        CompanyData data = Company("Zedland", null, "EUR", Registration("ZZ", "zz-tax"));
        Sale(data, "ZZ:none", 6000.00m, "EUR", "ZY");
        Sale(data, "ZZ:none", 6000.00m, "EUR", "ZX");

        List<UnregisteredPlace> places = UnregisteredSales.ByPlace(data, 2027, rules);

        Assert.Equal(["ZX", "ZY"], places.Select(p => p.Country).Order());
        Assert.All(places, p =>
        {
            Assert.Equal(12000.00m, p.Total);
            Assert.Equal(10000m, p.Threshold);
            Assert.False(string.IsNullOrEmpty(p.ThresholdText));
        });
    }

    [Fact]
    public void UnregisteredOntarioCompany_CanadaCountsSalesInEveryProvince()
    {
        CompanyData data = Company("Canada", "ON", "CAD");
        Sale(data, "CA:none", 20000.00m, "CAD", "CA", "ON");
        Sale(data, "CA:none", 15000.00m, "CAD", "CA", "QC");

        List<UnregisteredPlace> places = UnregisteredSales.ByPlace(data, 2027, Rules, YearEnd);

        UnregisteredPlace canada = places.Single(p => p.Region == null);
        Assert.Equal("CA", canada.Country);
        Assert.Equal(35000.00m, canada.Total);
        Assert.Equal(30000m, canada.Threshold);
        Assert.Equal(15000.00m, places.Single(p => p.Region == "QC").Total);
    }

    [Fact]
    public void UnregisteredQuebecCompany_NotShownTheOutsideQuebecThreshold()
    {
        CompanyData data = Company("Canada", "QC", "CAD");
        Sale(data, "CA:none", 15000.00m, "CAD", "CA", "QC");

        UnregisteredPlace place = Assert.Single(UnregisteredSales.ByPlace(data, 2027, Rules, YearEnd));

        Assert.Null(place.Region);
        Assert.DoesNotContain("outside Quebec", place.ThresholdText ?? string.Empty);
        Assert.Equal(15000.00m, place.Total);
    }

    [Fact]
    public void RefundsComeOffTheSales()
    {
        CompanyData data = Company("Zedland", null, "EUR", Registration("ZZ", "zz-tax"));
        Revenue sale = Sale(data, "ZZ:none", 6000.00m, "EUR", "ZY");
        data.Payments.Add(new Payment
        {
            Id = "PAY-1", RevenueId = sale.Id, Date = new DateTime(2027, 4, 1), OriginalCurrency = "EUR",
            Amount = -1000.00m, AmountUSD = -1000.00m, IsRefund = true
        });

        Assert.Equal(5000.00m, Assert.Single(UnregisteredSales.ByPlace(data, 2027, Rules)).Total);
    }

    [Fact]
    public void SaleWaitingForItsRate_IsPending()
    {
        CompanyData data = Company("Zedland", null, "EUR", Registration("ZZ", "zz-tax"));
        Sale(data, "ZZ:none", 6000.00m, "EUR", "ZY");
        Sale(data, "ZZ:none", 1000.00m, "CAD", "ZY").IsPendingConversion = true;

        UnregisteredPlace place = Assert.Single(UnregisteredSales.ByPlace(data, 2027, Rules));

        Assert.True(place.Pending);
        Assert.Equal(6000.00m, place.Total);
    }

    [Fact]
    public void Previous12Months_CountsLastYearsSalesInTheWindow()
    {
        CompanyData data = Company("Canada", "ON", "CAD");
        Sale(data, "CA:none", 20000.00m, "CAD", "CA", "ON", new DateTime(2026, 6, 1));
        Sale(data, "CA:none", 5000.00m, "CAD", "CA", "ON", new DateTime(2026, 2, 1));

        UnregisteredPlace place = Assert.Single(UnregisteredSales.ByPlace(data, 2027, Rules, new DateTime(2027, 3, 1)));

        Assert.Equal(20000.00m, place.Total);
    }

    [Fact]
    public void BlocThreshold_PassedLastYear_StillShowsAsPassed()
    {
        CompanyData data = Company("Zedland", null, "EUR", Registration("ZZ", "zz-tax"));
        Sale(data, "ZZ:none", 15000.00m, "EUR", "ZY", date: new DateTime(2026, 6, 1));
        Sale(data, "ZZ:none", 3000.00m, "EUR", "ZY");

        UnregisteredPlace place = Assert.Single(UnregisteredSales.ByPlace(data, 2027, Rules));

        Assert.Equal(15000.00m, place.Total);
        Assert.Equal(10000m, place.Threshold);
    }

    [Fact]
    public void BlocThreshold_LeavesOutSalesToBusinesses()
    {
        CompanyData data = Company("Zedland", null, "EUR", Registration("ZZ", "zz-tax"));
        data.Customers.Add(new Customer { Id = "cus-1", TaxNumber = "ZY123", Address = new Address { Country = "ZY" } });
        Sale(data, "ZZ:reverse-charge-sale", 8000.00m, "EUR", "ZY").CustomerId = "cus-1";
        Sale(data, "ZZ:none", 3000.00m, "EUR", "ZY");

        UnregisteredPlace place = Assert.Single(UnregisteredSales.ByPlace(data, 2027, Rules));

        Assert.Equal(3000.00m, place.Total);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TaxCollectedForAStateWithoutARegistration_IsOnItsLine(bool californiaRegistrationRemoved)
    {
        SalesTaxRulesService rules = SalesTaxTestRules.Service("US");
        TaxRegistration california = Registration("US", "us-ca");
        california.IsHome = false;
        CompanyData data = californiaRegistrationRemoved
            ? Company("United States", "TX", "USD", Registration("US", "us-tx"), california)
            : Company("United States", "TX", "USD", Registration("US", "us-tx"));
        Revenue sale = SalesTaxSchemesTests.Sale(data, rules, "US:ca", 100.00m, new DateTime(2027, 3, 1), "USD");
        sale.SupplyPlace = new SupplyPlace { Country = "US", Region = "CA" };
        data.Settings.Company.SalesTaxRegistrations.Remove(california);

        UnregisteredPlace place = Assert.Single(UnregisteredSales.ByPlace(data, 2027, rules, YearEnd));

        Assert.Equal("CA", place.Region);
        Assert.Equal(100.00m, place.Total);
        Assert.Equal(7.25m, place.Tax);
    }

    // LDR remote sellers FAQ: a remote seller over the threshold registers with the Sales and Use Tax Commission for Remote Sellers.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TexasBusiness_RegisteredWithTheRemoteSellersCommission_ClearsLouisiana(bool registered)
    {
        SalesTaxRulesService rules = SalesTaxTestRules.Service("US");
        TaxRegistration commission = Registration("US", "us-la-remote");
        commission.IsHome = false;
        CompanyData data = registered
            ? Company("United States", "TX", "USD", Registration("US", "us-tx"), commission)
            : Company("United States", "TX", "USD", Registration("US", "us-tx"));
        Sale(data, "US:la", 150000.00m, "USD", "US", "LA");

        List<UnregisteredPlace> places = UnregisteredSales.ByPlace(data, 2027, rules, YearEnd).ToList();

        if (registered)
        {
            Assert.Empty(places);
        }
        else
        {
            Assert.Equal("LA", Assert.Single(places).Region);
        }
    }

    [Fact]
    public void UnregisteredCzechBusiness_HomeSalesListedAgainstTheResidentThreshold()
    {
        SalesTaxRulesService rules = SalesTaxTestRules.Service("CZ");
        CompanyData data = Company("Czechia", null, "CZK");
        Sale(data, "CZ:none", 1000000.00m, "CZK", "CZ");

        UnregisteredPlace place = Assert.Single(UnregisteredSales.ByPlace(data, 2027, rules, YearEnd));

        Assert.Equal("CZ", place.Country);
        Assert.Equal(1000000.00m, place.Total);
        Assert.Equal(2000000m, place.Threshold);
    }
}
