using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Payroll.Za;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>South Africa's tax year, 1 March to the end of February, named by the year it ends.</summary>
public class ZaTaxYearTests
{
    [Fact]
    public void ADateBelongsToTheTaxYearEndingTheNextFebruary()
    {
        Assert.Equal(2026, ZaTaxYear.For(new DateTime(2026, 2, 28)));
        Assert.Equal(2027, ZaTaxYear.For(new DateTime(2026, 3, 1)));
        Assert.Equal(2027, ZaTaxYear.For(new DateTime(2026, 12, 24)));
        Assert.Equal(2027, ZaTaxYear.For(new DateTime(2027, 2, 28)));
    }

    [Fact]
    public void TheYearRunsFromTheFirstOfMarchToTheLastDayOfFebruary()
    {
        Assert.Equal(new DateTime(2026, 3, 1), ZaTaxYear.Start(2027));
        Assert.Equal(new DateTime(2027, 2, 28), ZaTaxYear.End(2027));
        Assert.Equal(new DateTime(2028, 2, 29), ZaTaxYear.End(2028));
    }

    [Fact]
    public void AgeIsCountedOnTheLastDayOfTheTaxYear()
    {
        Assert.Equal(66, ZaTaxYear.AgeAtYearEnd(new DateTime(1960, 3, 14), 2027));
        Assert.Equal(44, ZaTaxYear.AgeAtYearEnd(new DateTime(1982, 6, 14), 2027));
        Assert.Equal(65, ZaTaxYear.AgeAtYearEnd(new DateTime(1962, 2, 28), 2027));
        Assert.Equal(64, ZaTaxYear.AgeAtYearEnd(new DateTime(1962, 3, 1), 2027));
    }

    [Fact]
    public void AnUnknownBirthDateGivesMinusOne()
    {
        Assert.Equal(-1, ZaTaxYear.AgeAtYearEnd(null, 2027));
    }

    [Fact]
    public void PeriodsInYearFollowSarsTables()
    {
        Assert.Equal(12, ZaTaxYear.PeriodsInYear(PayFrequency.Monthly));
        Assert.Equal(26, ZaTaxYear.PeriodsInYear(PayFrequency.Biweekly));
        Assert.Equal(52, ZaTaxYear.PeriodsInYear(PayFrequency.Weekly));
    }

    [Fact]
    public void TwiceMonthlyPayIsRefused()
    {
        Assert.Throws<ZaPayrollNotSupportedException>(() => ZaTaxYear.PeriodsInYear(PayFrequency.SemiMonthly));
    }

    [Fact]
    public void TheLabelIsTheTwoCalendarYears()
    {
        Assert.Equal("2026/27", ZaTaxYear.Label(2027));
        Assert.Equal("1999/00", ZaTaxYear.Label(2000));
    }
}
