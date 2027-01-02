using ArgoBooks.Core.Models;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

/// <summary>The business types a Mexican company picks from, the legal forms each one covers, and its financial year.</summary>
public class CatalogBusinessTypeTests
{
    [Fact]
    public void MexicoListsItsOwnTypes()
    {
        Assert.Equal(
            [CompanyInfo.SoleProprietorship, CompanyInfo.Partnership, CompanyInfo.LimitedCompany, CompanyInfo.Corporation, CompanyInfo.NonProfit, CompanyInfo.OtherBusinessType],
            BusinessTypes.For("Mexico"));
        Assert.Equal(BusinessTypes.For("Mexico"), BusinessTypes.For("MX"));
    }

    [Theory]
    [InlineData(CompanyInfo.SoleProprietorship, "persona física con actividad empresarial, RESICO")]
    [InlineData(CompanyInfo.Partnership, "S.C.")]
    [InlineData(CompanyInfo.LimitedCompany, "S. de R.L. de C.V.")]
    [InlineData(CompanyInfo.Corporation, "S.A. de C.V., S.A.P.I. de C.V.")]
    [InlineData(CompanyInfo.NonProfit, "A.C., I.A.P.")]
    public void EachTypeNamesTheMexicanFormsItCovers(string type, string forms) =>
        Assert.Equal(forms, BusinessTypes.LocalForms("Mexico", type));

    [Fact]
    public void OtherNamesNoForm() => Assert.Null(BusinessTypes.LocalForms("Mexico", CompanyInfo.OtherBusinessType));

    [Fact]
    public void EveryMexicanTypeHasACalendarFinancialYear() =>
        Assert.All(BusinessTypes.For("Mexico"), type => Assert.Equal(YearStart.January, FinancialYear.DefaultFor("Mexico", type)));

    [Fact]
    public void ACorporationSavedBeforeLimitedCompaniesWereListedIsMarked()
    {
        var settings = new CompanySettings { AppVersion = "2.0.27" };
        settings.Company.Country = "Mexico";
        settings.Company.BusinessType = CompanyInfo.Corporation;

        BusinessTypes.MarkCorporationFromBefore(settings);

        Assert.True(settings.Company.CorporationFromBefore);
    }
}
