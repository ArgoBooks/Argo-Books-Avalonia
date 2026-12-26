using ArgoBooks.Mobile.UI;
using ArgoBooks.Mobile.UI.Features.Home;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Xunit;
using static ArgoBooks.Mobile.Tests.Features.Home.HomeTestBooks;
using ArgoBooks.Mobile.Tests.UI;

namespace ArgoBooks.Mobile.Tests.Features.Home;

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class HomeViewModelTests
{
    public HomeViewModelTests() => UseTestApp();

    private static (HomeViewModel Model, FakeBooks Books) Open(PhoneSnapshot? snapshot = null, SyncStatus? status = null)
    {
        var books = new FakeBooks(snapshot ?? Make(), CompanyUid);
        books.SetStatus(status ?? Fresh());
        return (new HomeViewModel(new FakeBooksHub(books)), books);
    }

    [Fact]
    public void WithoutAPairedCompanyItAsksToPair()
    {
        var model = new HomeViewModel(new FakeBooksHub());

        Assert.Equal(HomeState.NotPaired, model.State);
        Assert.True(model.ShowNotPaired);
    }

    [Fact]
    public void BeforeTheFirstBooksArriveItShowsTheSkeleton()
    {
        var model = new HomeViewModel(new FakeBooksHub(new FakeBooks(null, CompanyUid, "Maple Bakery")));

        Assert.Equal(HomeState.FirstSync, model.State);
        Assert.True(model.ShowSkeleton);
        Assert.Null(model.Hero);
        Assert.Equal("Maple Bakery", model.Title);
    }

    [Fact]
    public void WithBooksItShowsThisMonthByDefault()
    {
        var (model, _) = Open();

        Assert.Equal(HomeState.Ready, model.State);
        Assert.Equal("Maple Bakery", model.Title);
        Assert.Equal(SnapPeriodKeys.ThisMonth, model.SelectedPeriod);
        Assert.Equal("This month", model.PeriodName);
        Assert.Equal("Profit this month", model.Hero!.Label);
        Assert.Equal(6, model.CashFlow.Count);
        Assert.True(model.HasNeedsLook);
        Assert.True(model.HasRecent);
    }

    [Fact]
    public void ChoosingAPeriodChangesHomeAndIsRemembered()
    {
        var (model, _) = Open();

        model.SelectPeriod(SnapPeriodKeys.LastMonth);

        Assert.Equal("Loss last month", model.Hero!.Label);
        Assert.Equal("Last month", model.PeriodName);
        Assert.Equal(SnapPeriodKeys.LastMonth, MobileApp.Preferences.GetString(HomeViewModel.PeriodPreference));
        Assert.Equal(SnapPeriodKeys.LastMonth, Open().Model.SelectedPeriod);
    }

    [Fact]
    public void ARememberedPeriodTheBooksNoLongerHaveFallsBackToTheFirst()
    {
        MobileApp.Preferences.SetString(HomeViewModel.PeriodPreference, "last-decade");

        var (model, _) = Open();

        Assert.Equal(SnapPeriodKeys.ThisMonth, model.SelectedPeriod);
    }

    [Fact]
    public void ARouteCanAskForAPeriod()
    {
        var (model, _) = Open();

        model.OnNavigatedTo(new RouteRequest
        {
            Route = "home?period=last-month",
            Path = "home",
            Values = new Dictionary<string, string> { ["period"] = SnapPeriodKeys.LastMonth }
        });

        Assert.Equal(SnapPeriodKeys.LastMonth, model.SelectedPeriod);
    }

    [Fact]
    public void NewWaitingItemsShowUpAtOnce()
    {
        var (model, books) = Open();
        Assert.Null(model.Outbox);

        books.SetPending([Pending("a", PhoneOpKinds.ExpenseAdd, PendingState.Ready, "Staples", 12m, PhoneOpSources.Scan)]);

        Assert.Equal("1 receipt waiting to send", model.Outbox!.Title);
        Assert.Same(books.Pending[0], model.Recent[0].Pending);
    }

    [Fact]
    public void TheStaleBannerStaysClosedForTheRestOfTheDay()
    {
        var stale = new SyncStatus { Online = true, Stale = true, BooksUpdatedAt = Now.UtcDateTime.AddDays(-3), AsOf = Now.UtcDateTime };
        var (model, _) = Open(status: stale);
        Assert.Equal(SyncNoticeKind.Stale, model.Notice!.Kind);

        model.DismissNotice(model.Notice);

        Assert.Null(model.Notice);
        Assert.Null(Open(status: stale).Model.Notice);
    }

    [Fact]
    public void OfflineShowsWhenTheBooksAreFrom()
    {
        var (model, _) = Open(status: Fresh(online: false));

        Assert.StartsWith("Showing your books from", model.OfflineNote);
    }

    [Fact]
    public void TheEyeHidesAndShowsAmounts()
    {
        var (model, _) = Open();

        model.ToggleHideAmountsCommand.Execute(null);
        Assert.True(model.AmountsHidden);
        Assert.True(DisplaySettings.Current.HideAmounts);

        model.ToggleHideAmountsCommand.Execute(null);
        Assert.False(model.AmountsHidden);
    }

    [Fact]
    public void ThePeriodSheetMarksTheChosenPeriod()
    {
        var sheet = new PeriodSheetViewModel(Make(), SnapPeriodKeys.ThisYear);

        Assert.Equal(SnapPeriodKeys.ThisYear, Assert.Single(sheet.Rows, r => r.IsSelected).Key);
    }

    [Fact]
    public void TheCompanySheetListsEveryPairedCompany()
    {
        var first = new FakeBooks(Make(), CompanyUid);
        var second = new FakeBooks(null, "co-2", "Riverside Repairs");

        var sheet = new CompanySheetViewModel(new FakeBooksHub(first, second));

        Assert.Equal(["Maple Bakery", "Riverside Repairs"], sheet.Rows.Select(r => r.Name));
        Assert.True(sheet.Rows[0].IsCurrent);
    }
}

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class SearchViewModelTests
{
    public SearchViewModelTests() => UseTestApp();

    private static SearchViewModel Open(string? query = null) =>
        new(query, new FakeBooksHub(new FakeBooks(Make(), CompanyUid)));

    [Fact]
    public void AnEmptyBoxShowsAHintUntilSomethingWasSearched()
    {
        var model = Open();

        Assert.True(model.ShowHint);
        Assert.Empty(model.Rows);
    }

    [Fact]
    public void RecentSearchesAreNewestFirstWithoutRepeats()
    {
        var model = Open();
        foreach (var text in new[] { "kim", "staples", "KIM", "a", "b", "c", "d", "e" })
            model.Remember(text);

        Assert.Equal(["e", "d", "c", "b", "a", "KIM"], model.RecentSearches);
        Assert.Equal(SearchViewModel.RecentMax, model.RecentSearches.Count);
        Assert.False(Open().ShowHint);
        Assert.IsType<SearchHeaderRow>(Open().Rows[0]);
    }

    [Fact]
    public void ClearingRecentSearchesBringsTheHintBack()
    {
        var model = Open();
        model.Remember("kim");

        model.ClearRecentCommand.Execute(null);

        Assert.Empty(model.RecentSearches);
        Assert.True(model.ShowHint);
    }

    [Fact]
    public void ResultsAreGroupedWithTheTopThreeAndSeeAll()
    {
        var model = Open();
        var books = (FakeBooks)model.Books!;
        var snapshot = Make();
        for (var i = 0; i < 4; i++)
            snapshot.Lists.Transactions.Add(Transaction("k" + i, SnapTransactionKind.Revenue, Today.AddDays(-i), "Robert Kim", "Consulting", 10m + i));
        books.SetSnapshot(snapshot);

        model.Query = "kim";

        var more = Assert.Single(model.Rows.OfType<SearchMoreRow>());
        Assert.Equal("See all 5 transactions", more.Text);
        Assert.Equal(3, model.Rows.OfType<SearchResultRow>().Count(r => r.Hit.Kind == SearchKind.Transactions));

        model.SeeAllCommand.Execute(more);

        Assert.Empty(model.Rows.OfType<SearchMoreRow>());
        Assert.Equal(5, model.Rows.OfType<SearchResultRow>().Count(r => r.Hit.Kind == SearchKind.Transactions));
        var last = model.Rows.OfType<SearchResultRow>().Last(r => r.Hit.Kind == SearchKind.Transactions);
        Assert.True(last.IsLast);
    }

    [Fact]
    public void NothingFoundSaysWhatWasTyped()
    {
        var model = Open("zebra");

        Assert.True(model.ShowNothingFound);
        Assert.Equal("Nothing matches \u201Czebra\u201D", model.NothingFoundTitle);
        Assert.Empty(model.Rows);
    }

    [Fact]
    public void ARecentSearchFillsTheBox()
    {
        var model = Open();

        model.UseRecentCommand.Execute("kim");

        Assert.Equal("kim", model.Query);
        Assert.NotEmpty(model.Groups);
    }
}
