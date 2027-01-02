using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Reports;
using Xunit;

namespace ArgoBooks.Tests.Models;

public class FinancialYearTests
{
    [Theory]
    [InlineData("Australia", null, 7, 1)]
    [InlineData("Pakistan", null, 7, 1)]
    [InlineData("Bangladesh", null, 7, 1)]
    [InlineData("New Zealand", null, 4, 1)]
    [InlineData("India", null, 4, 1)]
    [InlineData("Sri Lanka", null, 4, 1)]
    [InlineData("United Kingdom", CompanyInfo.SoleProprietorship, 4, 6)]
    [InlineData("United Kingdom", CompanyInfo.Partnership, 4, 6)]
    [InlineData("United Kingdom", CompanyInfo.LimitedCompany, 1, 1)]
    [InlineData("Canada", CompanyInfo.SoleProprietorship, 1, 1)]
    [InlineData("United States", null, 1, 1)]
    [InlineData("Germany", null, 1, 1)]
    [InlineData(null, null, 1, 1)]
    public void DefaultFor_FollowsTheCountrysTaxYear(string? country, string? businessType, int month, int day)
    {
        Assert.Equal(new YearStart(month, day), FinancialYear.DefaultFor(country, businessType));
    }

    [Fact]
    public void For_UsesTheStoredStart_UnlessItIsNotAChoice()
    {
        var company = new CompanyInfo { Country = "Australia" };
        Assert.Equal(new YearStart(7, 1), FinancialYear.For(company));

        company.FinancialYearStartMonth = 10;
        Assert.Equal(new YearStart(10, 1), FinancialYear.For(company));

        company.FinancialYearStartDay = 15;
        Assert.Equal(new YearStart(7, 1), FinancialYear.For(company));

        company.FinancialYearStartMonth = 4;
        company.FinancialYearStartDay = 6;
        Assert.Equal(new YearStart(4, 6), FinancialYear.For(company));
        Assert.Equal(new YearStart(4, 6), FinancialYear.Stored(company));
    }

    [Fact]
    public void Choices_AreTheFirstOfEachMonthAndTheUkTaxYear()
    {
        Assert.Equal(13, FinancialYear.Choices.Count);
        Assert.Equal(YearStart.January, FinancialYear.Choices[0]);
        Assert.Equal(new YearStart(4, 6), FinancialYear.Choices[4]);
    }

    [Fact]
    public void AYear_IsNamedByTheYearItEndsIn()
    {
        var july = new YearStart(7, 1);

        Assert.Equal(new DateTime(2026, 7, 1), july.StartOn(new DateTime(2026, 12, 25)));
        Assert.Equal(new DateTime(2025, 7, 1), july.StartOn(new DateTime(2026, 6, 30)));
        Assert.Equal(2027, july.EndYearOf(new DateTime(2026, 12, 25)));
        Assert.Equal((new DateTime(2025, 7, 1), new DateTime(2026, 6, 30)), july.Ending(2026));
        Assert.Equal((new DateTime(2026, 4, 6), new DateTime(2027, 4, 5)), new YearStart(4, 6).Ending(2027));
        Assert.Equal((new DateTime(2026, 1, 1), new DateTime(2026, 12, 31)), YearStart.January.Ending(2026));
        Assert.Equal(2026, YearStart.January.EndYearOf(new DateTime(2026, 12, 31)));
    }

    [Fact]
    public void SoFar_RunsFromTheYearsFirstDayToTheEndOfToday()
    {
        var data = new CompanyData { Settings = { Company = { Country = "New Zealand" } } };

        var (start, end) = FinancialYear.SoFar(data, new DateTime(2026, 12, 25, 15, 0, 0));

        Assert.Equal(new DateTime(2026, 4, 1), start);
        Assert.Equal(new DateTime(2026, 12, 26).AddTicks(-1), end);
        Assert.Equal(new DateTime(2026, 1, 1), FinancialYear.SoFar(null, new DateTime(2026, 12, 25)).Start);
    }

    [Fact]
    public void ThisYearAndLastYear_FollowTheFinancialYear()
    {
        var now = new DateTime(2026, 12, 25, 10, 0, 0);
        var july = new YearStart(7, 1);

        Assert.Equal((new DateTime(2026, 7, 1), new DateTime(2026, 12, 26).AddTicks(-1)),
            DatePresetNames.GetDateRangeAsOf(DatePresetNames.YearToDate, now, null, july));
        Assert.Equal((new DateTime(2025, 7, 1), new DateTime(2026, 7, 1).AddTicks(-1)),
            DatePresetNames.GetDateRangeAsOf(DatePresetNames.LastYear, now, null, july));
        Assert.Equal((new DateTime(2026, 1, 1), new DateTime(2026, 12, 26).AddTicks(-1)),
            DatePresetNames.GetDateRangeAsOf(DatePresetNames.YearToDate, now));
        Assert.Equal((new DateTime(2026, 12, 1), new DateTime(2026, 12, 26).AddTicks(-1)),
            DatePresetNames.GetDateRangeAsOf(DatePresetNames.ThisMonth, now, null, july));
    }

    [Fact]
    public void ReportFilters_PassTheStartToThePresets()
    {
        var filters = new ReportFilters { DatePresetName = DatePresetNames.LastYear };

        var (start, end) = filters.GetDateRange(null, new YearStart(4, 6));

        Assert.Equal(4, start.Month);
        Assert.Equal(6, start.Day);
        Assert.Equal(start.AddYears(1).AddTicks(-1), end);
    }
}
