using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax;

public class RegistrationSuggestionsTests
{
    [Fact]
    public void FallbackSkipsOptionalAgencies()
    {
        SalesTaxRules zz = SalesTaxTestRules.Fixture("ZZ");
        zz.Code("standard")!.IsDefault = false;
        foreach (string id in new[] { "zz-north-local", "zz-north" })
        {
            TaxAgencyRule agency = SalesTaxTestRules.Fixture("ZZ").Agency("zz-tax")!;
            agency.Id = id;
            agency.Region = "North";
            agency.Optional = id == "zz-north-local";
            zz.Agencies.Add(agency);
        }

        TaxRegistration reg = Assert.Single(RegistrationSuggestions.For("Zedland", "North", SalesTaxTestRules.With(zz)));

        Assert.Equal("zz-north", reg.AgencyId);
    }

    [Fact]
    public void Ontario_RegistersWithCraAtTheFilesDefaults()
    {
        TaxAgencyRule cra = SalesTaxTestRules.Load("CA").Agency("ca-cra")!;

        TaxRegistration reg = Assert.Single(RegistrationSuggestions.For("Canada", "ON", SalesTaxTestRules.Service("CA")));

        Assert.Equal("ca-cra", reg.AgencyId);
        Assert.Equal("CA", reg.Country);
        Assert.Equal(cra.DefaultFrequency, reg.Frequency);
        Assert.Equal(cra.DefaultYearStartMonth, reg.YearStartMonth);
        Assert.Equal("regular", reg.FilingMethodId);
        Assert.True(reg.IsHome);
        Assert.False(reg.IsOss);
    }

    [Fact]
    public void BritishColumbia_RegistersWithCraAndBc()
    {
        List<TaxRegistration> regs = RegistrationSuggestions.For("Canada", "BC", SalesTaxTestRules.Service("CA"));

        Assert.Equal(["ca-bc", "ca-cra"], regs.Select(r => r.AgencyId).Order());
        Assert.Equal(SalesTaxTestRules.Load("CA").Agency("ca-bc")!.DefaultFrequency, regs.Single(r => r.AgencyId == "ca-bc").Frequency);
    }

    [Fact]
    public void Mexico_RegistersOnCashBasis_AsTheLawCountsIva()
    {
        TaxRegistration reg = Assert.Single(RegistrationSuggestions.For("Mexico", null, SalesTaxTestRules.Service("MX")));

        Assert.Equal("mx-sat", reg.AgencyId);
        Assert.True(reg.CashBasis);
    }

    [Fact]
    public void Quebec_RegistersWithTheAgenciesItsDefaultCodeOwes()
    {
        SalesTaxRules ca = SalesTaxTestRules.Load("CA");
        TaxCodeRule code = ca.Codes.Single(c => c.IsDefault && c.Region == "QC");
        List<string> expected = code.Parts
            .Select(p => ca.Part(p.PartId)!)
            .Select(p => p.AgencyForHomeRegion?.GetValueOrDefault("QC") ?? p.AgencyId)
            .Distinct().Order().ToList();

        List<TaxRegistration> regs = RegistrationSuggestions.For("Canada", "QC", SalesTaxTestRules.Service("CA"));

        Assert.Equal(expected, regs.Select(r => r.AgencyId).Order());
    }

    [Theory]
    [InlineData("Quebec")]
    [InlineData("Québec")]
    public void QuebecByName_RegistersWithRevenuQuebec(string province)
    {
        TaxRegistration reg = Assert.Single(RegistrationSuggestions.For("Canada", province, SalesTaxTestRules.Service("CA")));

        Assert.Equal("ca-rq", reg.AgencyId);
    }

    [Theory]
    [InlineData("Canada", "British Columbia", "BC")]
    [InlineData("CA", "bc", "BC")]
    [InlineData("United States", "Texas", "TX")]
    [InlineData("US", "new york", "NY")]
    [InlineData("United States", "TX", "TX")]
    [InlineData("Germany", " Bayern ", "Bayern")]
    [InlineData("Canada", " ", null)]
    [InlineData("India", "MH", "MH")]
    [InlineData("India", "Maharashtra", "MH")]
    [InlineData("IN", "maharashtra ", "MH")]
    [InlineData("India", "Orissa", "OD")]
    [InlineData("India", "Jammu & Kashmir", "JK")]
    [InlineData("India", "TG", "TS")]
    [InlineData("Pakistan", "Khyber Pakhtunkhwa", "KP")]
    [InlineData("Pakistan", "KPK", "KP")]
    [InlineData("Pakistan", "Islamabad Capital Territory", "IS")]
    [InlineData("Pakistan", "Punjab", "PB")]
    public void RegionNames_MapToCodes(string country, string region, string? expected)
    {
        Assert.Equal(expected, RegionCodes.Normalize(country, region));
    }

    [Fact]
    public void HomeRegionDefault_SkipsOtherRegionCodes()
    {
        SalesTaxRulesService rules = SalesTaxTestRules.With(SalesTaxTestRules.ZedlandWithHomeRegionCodes());

        TaxRegistration reg = Assert.Single(RegistrationSuggestions.For("Zedland", "North", rules));

        Assert.Equal("zz-tax", reg.AgencyId);
    }

    [Fact]
    public void UncheckedCountry_GetsOneCustomAgency()
    {
        TaxRegistration reg = Assert.Single(RegistrationSuggestions.For("Egypt", null, SalesTaxTestRules.Service()));

        Assert.Equal("custom:EG", reg.AgencyId);
        Assert.Equal("EG", reg.Country);
        Assert.True(reg.IsHome);
    }

    private static readonly SalesTaxRulesService UsRules = SalesTaxTestRules.Service("US");

    private static CompanyInfo UsCompany(string? state) => new() { Country = "United States", ProvinceState = state };

    [Theory]
    [InlineData("OR")]
    [InlineData("Oregon")]
    [InlineData("MT")]
    [InlineData("DE")]
    [InlineData("NH")]
    [InlineData("AK")]
    public void StateWithNoSalesTax_IsNeitherMissingNorUnchecked_AndGetsNoRegistration(string state)
    {
        Assert.Empty(RegistrationSuggestions.For("United States", state, UsRules));
        Assert.False(RegistrationSuggestions.MissingRegion(UsCompany(state), UsRules));
        Assert.Null(RegistrationSuggestions.UncheckedRegion(UsCompany(state), UsRules));
    }

    [Theory]
    [InlineData("NV")]
    [InlineData("New Mexico")]
    public void TaxingStateWithNoFile_IsUnchecked_AndGetsTheOwnersAgency(string state)
    {
        SalesTaxRulesService rules = SalesTaxTestRules.UsWithout("NV", "NM");
        TaxRegistration reg = Assert.Single(RegistrationSuggestions.For("United States", state, rules));

        Assert.Equal("custom:US", reg.AgencyId);
        Assert.Equal("US", reg.Country);
        Assert.True(reg.IsHome);
        Assert.False(RegistrationSuggestions.MissingRegion(UsCompany(state), rules));
        Assert.Equal(RegionCodes.Normalize("United States", state), RegistrationSuggestions.UncheckedRegion(UsCompany(state), rules));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Atlantis")]
    public void UsCompanyWithoutARealState_IsStillMissingIt(string? state)
    {
        Assert.True(RegistrationSuggestions.MissingRegion(UsCompany(state), UsRules));
        Assert.Null(RegistrationSuggestions.UncheckedRegion(UsCompany(state), UsRules));
    }
}
