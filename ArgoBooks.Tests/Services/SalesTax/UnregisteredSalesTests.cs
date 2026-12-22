using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax;

public class UnregisteredSalesTests
{
    private static readonly SalesTaxRulesService Rules = SalesTaxTestRules.Service("CA");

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

    private static void Sale(CompanyData data, string codeId, decimal amount, string currency, string country, string? region = null) =>
        data.Revenues.Add(new Revenue
        {
            Id = "REV-" + (data.Revenues.Count + 1), Date = new DateTime(2027, 3, 1), OriginalCurrency = currency,
            Total = amount, TotalUSD = amount, TaxCodeId = codeId,
            SupplyPlace = new SupplyPlace { Country = country, Region = region }
        });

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

        Assert.Empty(UnregisteredSales.ByPlace(data, 2027, Rules));
    }

    [Fact]
    public void QuebecCompany_SalesToBritishColumbia_ListedAgainstBcThreshold()
    {
        CompanyData data = Company("Canada", "QC", "CAD", Registration("CA", "ca-rq"));
        Sale(data, "CA:gst", 500.00m, "CAD", "CA", "BC");

        UnregisteredPlace place = Assert.Single(UnregisteredSales.ByPlace(data, 2027, Rules));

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

        UnregisteredPlace place = Assert.Single(UnregisteredSales.ByPlace(data, 2027, Rules));

        Assert.Equal("QC", place.Region);
        Assert.Equal(30000m, place.Threshold);
        Assert.Equal("CAD", place.Currency);
    }
}
