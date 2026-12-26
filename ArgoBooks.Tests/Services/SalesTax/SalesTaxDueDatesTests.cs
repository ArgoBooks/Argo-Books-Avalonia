using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax;

public class SalesTaxDueDatesTests
{
    private static readonly DateTime EndOfQ1 = new(2027, 3, 31);

    [Fact]
    public void CanadaQuarterly()
    {
        Assert.Equal(new DateTime(2027, 4, 30), SalesTaxDueDates.For(SalesTaxTestRules.Load("CA"), "ca-cra", EndOfQ1, SalesTaxFrequency.Quarterly));
    }

    [Fact]
    public void EndOfMonthPlusDays()
    {
        Assert.Equal(new DateTime(2027, 5, 7), SalesTaxDueDates.For(SalesTaxTestRules.Fixture("ZZ"), "zz-tax", EndOfQ1, SalesTaxFrequency.Quarterly));
    }

    // The quarter ending 30 June 2027 is due 7 August 2027, a Saturday.
    [Theory]
    [InlineData(null, 7)]
    [InlineData(TaxAgencyRule.WeekendBefore, 6)]
    [InlineData(TaxAgencyRule.WeekendAfter, 9)]
    public void AWeekendDate_MovesAsTheAgencySays(string? weekend, int day)
    {
        SalesTaxRules rules = SalesTaxTestRules.Fixture("ZZ");
        rules.Agencies[0].Weekend = weekend;

        Assert.Equal(new DateTime(2027, 8, day), SalesTaxDueDates.For(rules, "zz-tax", new DateTime(2027, 6, 30), SalesTaxFrequency.Quarterly));
    }

    [Fact]
    public void UncheckedOrNoRule_GiveNoDate()
    {
        Assert.Null(SalesTaxDueDates.For(null, "custom:EG", EndOfQ1, SalesTaxFrequency.Quarterly));
        Assert.Null(SalesTaxDueDates.For(SalesTaxTestRules.Fixture("ZZ"), "zz-tax", EndOfQ1, SalesTaxFrequency.Monthly));

        TaxRegistration egypt = new() { Id = "eg", Country = "EG", AgencyId = "custom:EG", Frequency = SalesTaxFrequency.Quarterly, IsHome = true };
        Assert.Null(SalesTaxDueDates.For(egypt, EndOfQ1, SalesTaxTestRules.Service()));
    }

    [Fact]
    public void OneStopShop_UsesTheBlocsRule()
    {
        TaxRegistration oss = new() { Id = "oss", Country = "ZZ", AgencyId = "zz-oss", IsOss = true, Frequency = SalesTaxFrequency.Quarterly };

        Assert.Equal(new DateTime(2027, 4, 30), SalesTaxDueDates.For(oss, EndOfQ1, SalesTaxTestRules.Service()));
        Assert.Equal(new DateTime(2027, 4, 30), SalesTaxDueDates.For(SalesTaxTestRules.Fixture("ZB"), "zz-oss", EndOfQ1, SalesTaxFrequency.Quarterly));
    }

    [Fact]
    public void ExceptionForOneFilingMethod()
    {
        SalesTaxRules zz = SalesTaxTestRules.Fixture("ZZ");
        zz.Agency("zz-tax")!.Due[0].Exceptions.Add(new DueException { PeriodEndMonth = 3, Months = 1, Day = 18, FilingMethods = ["deemed"] });

        Assert.Equal(new DateTime(2027, 4, 18), SalesTaxDueDates.For(zz, "zz-tax", EndOfQ1, SalesTaxFrequency.Quarterly, null, "deemed"));
        Assert.Equal(new DateTime(2027, 5, 7), SalesTaxDueDates.For(zz, "zz-tax", EndOfQ1, SalesTaxFrequency.Quarterly, null, "regular"));
        Assert.Equal(new DateTime(2027, 5, 7), SalesTaxDueDates.For(zz, "zz-tax", EndOfQ1, SalesTaxFrequency.Quarterly));

        TaxRegistration reg = new() { Id = "zz", Country = "ZZ", AgencyId = "zz-tax", Frequency = SalesTaxFrequency.Quarterly, FilingMethodId = "deemed", IsHome = true };
        Assert.Equal(new DateTime(2027, 4, 18), SalesTaxDueDates.For(reg, EndOfQ1, SalesTaxTestRules.With(zz)));
    }

    [Fact]
    public void Exception_AppliesToItsBusinessTypeOnly()
    {
        SalesTaxRules ca = SalesTaxTestRules.Load("CA");
        DateTime yearEnd = new(2026, 12, 31);

        Assert.Equal(new DateTime(2027, 3, 31), SalesTaxDueDates.For(ca, "ca-cra", yearEnd, SalesTaxFrequency.Yearly));
        Assert.Equal(new DateTime(2027, 4, 30), SalesTaxDueDates.For(ca, "ca-cra", yearEnd, SalesTaxFrequency.Yearly, CompanyInfo.SoleProprietorship));
    }
}
