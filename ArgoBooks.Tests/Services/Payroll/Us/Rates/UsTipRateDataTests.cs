using ArgoBooks.Core.Models.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.Rates;

public class UsTipRateDataTests
{
    [Theory]
    [InlineData("2026-07")]
    [InlineData("2027-01")]
    public void TheEditionsMarkCashTipsNotWithheld(string edition)
    {
        // Mississippi DOR withholding FAQ; 61 Pa. Code 113.2.
        Assert.Equal(["MS", "PA"], StatesWhere(edition, state => state.CashTipsNotWithheld));
    }

    [Theory]
    [InlineData("2026-07")]
    [InlineData("2027-01")]
    public void TheEditionsMarkProgramsThatLeaveOutTips(string edition)
    {
        List<string> excluding = UsTestEditions.Load(edition).States.Values
            .SelectMany(versions => versions)
            .SelectMany(state => state.Programs.Where(p => p.ExcludesTips).Select(p => $"{state.State}:{p.Code}"))
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

        // RCW 50A.05.010(22)(d) and 50B.04.010(16).
        Assert.Equal(["WA:PFML", "WA:WACARES"], excluding);
    }

    [Theory]
    [InlineData("2026-07")]
    [InlineData("2027-01")]
    public void TheEditionsAreAtLeastRevisionFour(string edition)
    {
        Assert.True(UsTestEditions.Load(edition).Revision >= 4);
    }

    [Fact]
    public void GeorgiaAsksForQuarterlyTipTotalsFrom2027()
    {
        // HB 463 and the Georgia DOR withholding guide revised September 2026.
        Assert.Empty(StatesWhere("2026-07", state => state.QuarterlyTipTotals));
        Assert.Equal(["GA"], StatesWhere("2027-01", state => state.QuarterlyTipTotals));
    }

    private static List<string> StatesWhere(string edition, Func<UsStateRates, bool> marked) =>
        UsTestEditions.Load(edition).States.Values
            .SelectMany(versions => versions)
            .Where(marked)
            .Select(state => state.State)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();
}
