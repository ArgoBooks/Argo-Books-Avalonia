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
    public void UnitedKingdom_StoresSoleTraderAsSoleProprietorship()
    {
        Assert.Equal(
            ["Sole Proprietorship", "Partnership", "Limited Company", "LLP", "Charity", "Other"],
            BusinessTypes.For("United Kingdom"));
        Assert.Equal(CompanyInfo.SoleProprietorship, BusinessTypes.For("GB")[0]);
    }

    [Theory]
    [InlineData("France")]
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
}
