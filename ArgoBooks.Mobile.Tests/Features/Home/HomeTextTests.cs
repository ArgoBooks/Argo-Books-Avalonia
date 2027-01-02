using ArgoBooks.Mobile.UI.Features.Home;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Xunit;
using static ArgoBooks.Mobile.Tests.Features.Home.HomeTestBooks;
using ArgoBooks.Mobile.Tests.UI;

namespace ArgoBooks.Mobile.Tests.Features.Home;

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class HomeTextTests
{
    [Theory]
    [InlineData(2026, 12, 1, 2026, 12, 23, false, "Dec 1 – 23")]
    [InlineData(2026, 12, 1, 2026, 12, 23, true, "1 – 23 Dec")]
    [InlineData(2026, 10, 1, 2026, 12, 23, false, "Oct 1 – Dec 23")]
    [InlineData(2025, 1, 1, 2025, 12, 31, false, "Jan 1 – Dec 31, 2025")]
    [InlineData(2025, 12, 24, 2026, 12, 23, false, "Dec 24, 2025 – Dec 23, 2026")]
    [InlineData(2025, 11, 1, 2025, 11, 30, false, "Nov 1 – 30, 2025")]
    public void RangesAreWrittenTheCompanysWay(int fy, int fm, int fd, int ty, int tm, int td, bool dayFirst, string expected)
    {
        Assert.Equal(expected, HomeText.Range(new DateOnly(fy, fm, fd), new DateOnly(ty, tm, td), Today, dayFirst));
    }

    [Fact]
    public void NamesListUpToThreeThenCountTheRest()
    {
        Assert.Equal("Kevin Lee", HomeText.Names(["Kevin Lee"]));
        Assert.Equal("Kevin Lee and Robert Kim", HomeText.Names(["Kevin Lee", "Robert Kim"]));
        Assert.Equal("A, B and C", HomeText.Names(["A", "B", "C"]));
        Assert.Equal("A, B and 3 more", HomeText.Names(["A", "B", "C", "D", "E"]));
    }

    [Fact]
    public void PercentagesUseARealMinusSign()
    {
        Assert.Equal("18%", HomeText.Percent(0.184m));
        Assert.Equal("\u221228%", HomeText.Percent(-0.28m));
        Assert.Equal("Under 1% of spending", HomeText.Share(1m, 1000m));
        Assert.Equal(string.Empty, HomeText.Share(1m, 0m));
    }

    [Fact]
    public void HeroLabelsSayProfitOrLoss()
    {
        Assert.Equal("Profit this quarter", HomeText.HeroLabel(SnapPeriodKeys.ThisQuarter, loss: false));
        Assert.Equal("Loss in the last 12 months", HomeText.HeroLabel(SnapPeriodKeys.Last12Months, loss: true));
    }

    [Fact]
    public void ComparisonsNameThePeriodBefore()
    {
        var november = new SnapPeriodTotals { From = new DateOnly(2026, 11, 1), To = new DateOnly(2026, 11, 23) };
        var lastQuarter = new SnapPeriodTotals { From = new DateOnly(2026, 7, 1), To = new DateOnly(2026, 9, 23) };

        Assert.Equal("November", HomeText.PreviousLong(SnapPeriodKeys.ThisMonth, november));
        Assert.Equal("Nov", HomeText.PreviousShort(SnapPeriodKeys.ThisMonth, november));
        Assert.Equal("Q3", HomeText.PreviousShort(SnapPeriodKeys.ThisQuarter, lastQuarter));
        Assert.Equal("before", HomeText.PreviousShort(SnapPeriodKeys.ThisYear, null));
    }

    [Fact]
    public void WaitingThingsAreNamedByWhatTheyAre()
    {
        Assert.Equal("2 receipts", HomeText.Things(
        [
            Pending("a", PhoneOpKinds.ExpenseAdd, PendingState.Ready, source: PhoneOpSources.Scan),
            Pending("b", PhoneOpKinds.ReceiptAttach, PendingState.Ready)
        ]));
        Assert.Equal("1 expense", HomeText.Things([Pending("a", PhoneOpKinds.ExpenseAdd, PendingState.Ready, source: PhoneOpSources.Manual)]));
        Assert.Equal("2 items", HomeText.Things(
        [
            Pending("a", PhoneOpKinds.TripAdd, PendingState.Ready),
            Pending("b", PhoneOpKinds.InvoiceCreate, PendingState.Ready)
        ]));
    }
}
