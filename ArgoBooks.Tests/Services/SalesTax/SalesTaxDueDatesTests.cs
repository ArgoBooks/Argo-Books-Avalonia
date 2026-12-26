using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services;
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

    // The Q2 2027 return falls on Saturday 7 August 2027.
    [Fact]
    public void WeekendDueDate_MovesToMonday_OnlyWhereTheAgencyMovesIt()
    {
        SalesTaxRules zz = SalesTaxTestRules.Fixture("ZZ");
        DateTime endOfQ2 = new(2027, 6, 30);

        Assert.Equal(new DateTime(2027, 8, 7), SalesTaxDueDates.For(zz, "zz-tax", endOfQ2, SalesTaxFrequency.Quarterly));

        zz.Agency("zz-tax")!.Weekend = TaxAgencyRule.WeekendAfter;
        Assert.Equal(new DateTime(2027, 8, 9), SalesTaxDueDates.For(zz, "zz-tax", endOfQ2, SalesTaxFrequency.Quarterly));
        Assert.Equal(new DateTime(2027, 5, 7), SalesTaxDueDates.For(zz, "zz-tax", EndOfQ1, SalesTaxFrequency.Quarterly));
    }

    [Fact]
    public void PublishedMove_WinsOverTheWeekendRule()
    {
        SalesTaxRules zz = SalesTaxTestRules.Fixture("ZZ");
        TaxAgencyRule agency = zz.Agency("zz-tax")!;
        agency.Weekend = TaxAgencyRule.WeekendAfter;
        agency.DueDateMoves = [new DueDateMove { From = new DateTime(2027, 8, 7), To = new DateTime(2027, 8, 12) }];

        Assert.Equal(new DateTime(2027, 8, 12), SalesTaxDueDates.For(zz, "zz-tax", new DateTime(2027, 6, 30), SalesTaxFrequency.Quarterly));
    }

    // STA notice on the 2026 filing calendar: the October return moves from the 15th to the 26th after National Day.
    [Fact]
    public void China_UsesThePublishedHolidayMoves_AndMovesWeekendsAfterThem()
    {
        SalesTaxRules cn = SalesTaxTestRules.Load("CN");

        Assert.Equal(new DateTime(2026, 10, 26), SalesTaxDueDates.For(cn, "cn-sta", new DateTime(2026, 9, 30), SalesTaxFrequency.Monthly));
        Assert.Equal(new DateTime(2026, 12, 15), SalesTaxDueDates.For(cn, "cn-sta", new DateTime(2026, 11, 30), SalesTaxFrequency.Monthly));
        Assert.Equal(new DateTime(2027, 5, 17), SalesTaxDueDates.For(cn, "cn-sta", new DateTime(2027, 4, 30), SalesTaxFrequency.Monthly));
    }

    [Theory]
    [InlineData("AU", "au-ato")]
    [InlineData("NZ", "nz-ird")]
    [InlineData("KR", "kr-nts")]
    [InlineData("TW", "tw-nta")]
    [InlineData("CN", "cn-sta")]
    public void AsiaPacificAgencies_MoveWeekendDueDates(string cc, string agencyId)
    {
        Assert.Equal(TaxAgencyRule.WeekendAfter, SalesTaxTestRules.Load(cc).Agency(agencyId)!.Weekend);
    }

    // CBIC rule 61(5): quarterly GSTR-3B is due the 22nd in one group of States and the 24th in the other.
    [Theory]
    [InlineData("MH", 22)]
    [InlineData("KA", 22)]
    [InlineData("DL", 24)]
    [InlineData("WB", 24)]
    [InlineData(null, 22)]
    public void India_QuarterlyReturn_DueDayDependsOnTheState(string? state, int day)
    {
        SalesTaxRules india = SalesTaxTestRules.Load("IN");

        Assert.Equal(new DateTime(2027, 4, day), SalesTaxDueDates.For(india, "in-gst", EndOfQ1, SalesTaxFrequency.Quarterly, null, "regular", region: state));
    }

    [Fact]
    public void India_CompositionDealer_FilesOnThe18th_InEveryState()
    {
        SalesTaxRules india = SalesTaxTestRules.Load("IN");

        Assert.Equal(new DateTime(2027, 4, 18), SalesTaxDueDates.For(india, "in-gst", EndOfQ1, SalesTaxFrequency.Quarterly, null, "composition", region: "DL"));
    }

    [Fact]
    public void India_HomeRegistration_ReadsTheStateFromTheCompany()
    {
        TaxRegistration reg = new() { Id = "in", Country = "IN", AgencyId = "in-gst", Frequency = SalesTaxFrequency.Quarterly, FilingMethodId = "regular", IsHome = true };
        var data = new CompanyData();
        data.Settings.Company.Country = "India";
        data.Settings.Company.ProvinceState = "Delhi";

        Assert.Equal("DL", SalesTaxPeriods.HomeRegionOf(data, reg));
        Assert.Equal(new DateTime(2027, 4, 24), SalesTaxDueDates.For(reg, EndOfQ1, SalesTaxTestRules.Service("IN"), null, SalesTaxPeriods.HomeRegionOf(data, reg)));
    }

    // GSTN QRMP FAQ Q8: tax for the first two months of the quarter is paid by the 25th of the next month.
    [Fact]
    public void India_QuarterlyRegularFiler_PaysTheFirstTwoMonthsByThe25th()
    {
        TaxRegistration reg = new() { Id = "in", Country = "IN", AgencyId = "in-gst", Frequency = SalesTaxFrequency.Quarterly, FilingMethodId = "regular", IsHome = true };

        IReadOnlyList<MonthlyPayment> payments = SalesTaxDueDates.PaymentsFor(reg, new DateTime(2027, 1, 1), EndOfQ1, SalesTaxTestRules.Service("IN"));

        Assert.Equal(new[] { new MonthlyPayment(new DateTime(2027, 1, 1), new DateTime(2027, 2, 25)), new MonthlyPayment(new DateTime(2027, 2, 1), new DateTime(2027, 3, 25)) }, payments);
    }

    [Fact]
    public void India_CompositionAndMonthlyFilers_PayWithTheReturn()
    {
        SalesTaxRulesService rules = SalesTaxTestRules.Service("IN");
        TaxRegistration composition = new() { Id = "in", Country = "IN", AgencyId = "in-gst", Frequency = SalesTaxFrequency.Quarterly, FilingMethodId = "composition", IsHome = true };
        TaxRegistration monthly = new() { Id = "in", Country = "IN", AgencyId = "in-gst", Frequency = SalesTaxFrequency.Monthly, FilingMethodId = "regular", IsHome = true };

        Assert.Empty(SalesTaxDueDates.PaymentsFor(composition, new DateTime(2027, 1, 1), EndOfQ1, rules));
        Assert.Empty(SalesTaxDueDates.PaymentsFor(monthly, new DateTime(2027, 3, 1), EndOfQ1, rules));
    }

    // IRD VAT page: tax is paid by the 20th of the next month and the return is due at the end of the month after the period.
    [Fact]
    public void SriLanka_PaysEachMonthByThe20th_AndFilesAtTheEndOfTheNextMonth()
    {
        SalesTaxRulesService rules = SalesTaxTestRules.Service("LK");
        TaxRegistration monthly = new() { Id = "lk", Country = "LK", AgencyId = "lk-ird", Frequency = SalesTaxFrequency.Monthly, FilingMethodId = "regular", IsHome = true };
        TaxRegistration quarterly = new() { Id = "lk", Country = "LK", AgencyId = "lk-ird", Frequency = SalesTaxFrequency.Quarterly, FilingMethodId = "regular", IsHome = true };

        Assert.Equal(new DateTime(2027, 2, 28), SalesTaxDueDates.For(monthly, new DateTime(2027, 1, 31), rules));
        Assert.Equal(new[] { new MonthlyPayment(new DateTime(2027, 1, 1), new DateTime(2027, 2, 20)) },
            SalesTaxDueDates.PaymentsFor(monthly, new DateTime(2027, 1, 1), new DateTime(2027, 1, 31), rules));

        Assert.Equal(new DateTime(2027, 4, 30), SalesTaxDueDates.For(quarterly, EndOfQ1, rules));
        Assert.Equal(new[] { new DateTime(2027, 2, 20), new DateTime(2027, 3, 20), new DateTime(2027, 4, 20) },
            SalesTaxDueDates.PaymentsFor(quarterly, new DateTime(2027, 1, 1), EndOfQ1, rules).Select(p => p.Due));
    }

    // IRD notice PN/SSCL/2021-01: the levy is paid monthly by the 20th and its quarterly return is due the 20th after the quarter.
    [Fact]
    public void SriLanka_Sscl_QuarterlyReturnOnThe20th()
    {
        SalesTaxRulesService rules = SalesTaxTestRules.Service("LK");
        TaxRegistration sscl = new() { Id = "sscl", Country = "LK", AgencyId = "lk-sscl", Frequency = SalesTaxFrequency.Quarterly, FilingMethodId = "sscl", SchemeOption = "services", IsHome = true };

        Assert.Equal(new DateTime(2027, 4, 20), SalesTaxDueDates.For(sscl, EndOfQ1, rules));
        Assert.Equal(3, SalesTaxDueDates.PaymentsFor(sscl, new DateTime(2027, 1, 1), EndOfQ1, rules).Count);
    }

    // DJP Coretaxpedia: PPN is paid and the SPT Masa PPN filed by the end of the following month.
    [Fact]
    public void Indonesia_MonthlyReturn_DueAtTheEndOfTheNextMonth()
    {
        Assert.Equal(new DateTime(2027, 2, 28), SalesTaxDueDates.For(SalesTaxTestRules.Load("ID"), "id-djp", new DateTime(2027, 1, 31), SalesTaxFrequency.Monthly));
    }
}
