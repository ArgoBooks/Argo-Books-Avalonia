using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Models;

public class BusinessTypesTests
{
    [Fact]
    public void Canada()
    {
        Assert.Equal(
            ["Sole Proprietorship", "Partnership", "Corporation", "Co-operative", "Non-Profit", "Other"],
            BusinessTypes.For("Canada"));
    }

    [Fact]
    public void UnitedStates_ByNameOrCode()
    {
        string[] expected = ["Sole Proprietorship", "Partnership", "LLC", "S Corporation", "C Corporation", "Non-Profit", "Other"];

        Assert.Equal(expected, BusinessTypes.For("United States"));
        Assert.Equal(expected, BusinessTypes.For("US"));
    }

    [Fact]
    public void PuertoRico_OffersLlcAndCorporation()
    {
        Assert.Equal(["Sole Proprietorship", "Partnership", "LLC", "Corporation", "Non-Profit", "Other"], BusinessTypes.For("Puerto Rico"));
    }

    [Fact]
    public void UnitedKingdom_StoresSoleTraderAsSoleProprietorship()
    {
        Assert.Equal(
            ["Sole Proprietorship", "Partnership", "Limited Company", "LLP", "Charity", "Other"],
            BusinessTypes.For("United Kingdom"));
        Assert.Equal(CompanyInfo.SoleProprietorship, BusinessTypes.For("GB")[0]);
    }

    [Theory]
    [InlineData("Brazil")]
    [InlineData(null)]
    [InlineData("Nowhere")]
    public void EveryOtherCountry(string? country)
    {
        Assert.Equal(["Sole Proprietorship", "Partnership", "Corporation", "Non-Profit", "Other"], BusinessTypes.For(country));
    }

    [Fact]
    public void SavedTypeOutsideTheList_IsStillOffered()
    {
        var options = BusinessTypes.OptionsFor("United States", "Corporation");

        Assert.Equal("Corporation", options[^1]);
        Assert.Equal(BusinessTypes.For("United States").Count + 1, options.Count);
        Assert.Equal(BusinessTypes.For("Canada"), BusinessTypes.OptionsFor("Canada", "Corporation", null, ""));
    }

    [Fact]
    public void CanadianSoleProprietorship_GetsTheSoleProprietorDueDate()
    {
        string soleProprietorship = BusinessTypes.For("Canada")[0];
        DateTime yearEnd = new(2026, 12, 31);

        Assert.Equal(new DateTime(2027, 4, 30),
            SalesTaxDueDates.For(SalesTaxTestRules.Load("CA"), "ca-cra", yearEnd, SalesTaxFrequency.Yearly, soleProprietorship));
    }

    [Fact]
    public void Australia_HasTrusts()
    {
        Assert.Equal(["Sole Proprietorship", "Partnership", "Limited Company", "Trust", "Non-Profit", "Other"], BusinessTypes.For("Australia"));
        Assert.Equal("Pty Ltd", BusinessTypes.LocalForms("AU", CompanyInfo.LimitedCompany));
        Assert.True(BusinessTypes.SaysSoleTrader("Australia"));
    }

    [Fact]
    public void NewZealand_HasLookThroughCompaniesAndTrusts()
    {
        var types = BusinessTypes.For("New Zealand");

        Assert.Contains(CompanyInfo.LookThroughCompany, types);
        Assert.Contains(CompanyInfo.Trust, types);
        Assert.True(BusinessTypes.SaysSoleTrader("NZ"));
    }

    [Fact]
    public void India_HasLlpsAndHinduUndividedFamilies()
    {
        var types = BusinessTypes.For("India");

        Assert.Contains(CompanyInfo.Llp, types);
        Assert.Contains(CompanyInfo.HinduUndividedFamily, types);
        Assert.False(BusinessTypes.SaysSoleTrader("India"));
    }

    [Fact]
    public void Germany_NamesItsLegalForms()
    {
        Assert.Equal("GmbH, UG", BusinessTypes.LocalForms("Germany", CompanyInfo.LimitedCompany));
        Assert.Equal("Einzelunternehmen", BusinessTypes.LocalForms("DE", CompanyInfo.SoleProprietorship));
        Assert.Null(BusinessTypes.LocalForms("DE", CompanyInfo.OtherBusinessType));
        Assert.Null(BusinessTypes.LocalForms("Canada", CompanyInfo.Corporation));
    }

    [Theory]
    [InlineData("FR")]
    [InlineData("SE")]
    [InlineData("JP")]
    [InlineData("PL")]
    public void EveryCountry_StoresTheSoleOwnerAsSoleProprietorship(string country)
    {
        Assert.Equal(CompanyInfo.SoleProprietorship, BusinessTypes.For(country)[0]);
    }

    [Fact]
    public void EveryListedType_IsAKnownStoredValue()
    {
        string[] known =
        [
            CompanyInfo.SoleProprietorship, CompanyInfo.Partnership, CompanyInfo.Corporation, CompanyInfo.Llc,
            CompanyInfo.SCorporation, CompanyInfo.CCorporation, CompanyInfo.CoOperative, CompanyInfo.LimitedCompany,
            CompanyInfo.Llp, CompanyInfo.Charity, CompanyInfo.NonProfit, CompanyInfo.Trust,
            CompanyInfo.LookThroughCompany, CompanyInfo.HinduUndividedFamily, CompanyInfo.OtherBusinessType
        ];

        foreach (var country in ArgoBooks.Core.Data.Countries.All)
        {
            var types = BusinessTypes.For(country.Code);
            Assert.All(types, t => Assert.Contains(t, known));
            Assert.Equal(types.Count, types.Distinct().Count());
            Assert.Equal(CompanyInfo.OtherBusinessType, types[^1]);
        }
    }

    [Fact]
    public void FrenchSoleProprietorship_KeepsItsEarlierDueDate()
    {
        string soleProprietorship = BusinessTypes.For("France")[0];
        DateTime monthEnd = new(2026, 11, 30);

        Assert.Equal(new DateTime(2026, 12, 15),
            SalesTaxDueDates.For(SalesTaxTestRules.Load("FR"), "fr-dgfip", monthEnd, SalesTaxFrequency.Monthly, soleProprietorship));
    }

    [Theory]
    [InlineData("Germany", "Corporation", "2.0.27", true)]
    [InlineData("Germany", "Corporation", "2.0.28", false)]
    [InlineData("Germany", "Limited Company", "2.0.27", false)]
    [InlineData("Canada", "Corporation", "2.0.27", false)]
    public void ACorporationSavedBeforeLimitedCompaniesWereListed_IsMarked(string country, string type, string version, bool marked)
    {
        var settings = new CompanySettings { AppVersion = version };
        settings.Company.Country = country;
        settings.Company.BusinessType = type;

        BusinessTypes.MarkCorporationFromBefore(settings);

        Assert.Equal(marked, settings.Company.CorporationFromBefore);
    }
}
