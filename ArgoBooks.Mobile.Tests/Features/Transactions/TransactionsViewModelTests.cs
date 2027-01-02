using ArgoBooks.Mobile.UI.Features.Transactions;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Xunit;
using static ArgoBooks.Mobile.Tests.Features.Transactions.TransactionsTestData;
using ArgoBooks.Mobile.Tests.UI;

namespace ArgoBooks.Mobile.Tests.Features.Transactions;

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class TransactionsViewModelTests
{
    public TransactionsViewModelTests()
    {
        UiThread.Post = action => action();
        ArgoBooks.Mobile.Tests.UI.HeadlessAvalonia.Ensure();
    }

    private static (TransactionsViewModel Model, RecordingHost Host, FakeBooks Books) Create(PhoneSnapshot? snapshot = null)
    {
        var (books, hub) = Company(snapshot);
        var host = new RecordingHost();
        return (new TransactionsViewModel(hub, host, Clock), host, books);
    }

    [Fact]
    public void ShowsEveryDayNewestFirst()
    {
        var (model, _, _) = Create();

        Assert.Equal(TransactionListState.List, model.State);
        Assert.Equal(new DateOnly(2026, 12, 19), model.Days[0].Date);
        Assert.Equal("Add", model.FabText);
    }

    [Fact]
    public void RouteArgumentsPickTheSegmentAndPeriod()
    {
        var (model, _, _) = Create();

        model.OnNavigatedTo(RouteRequest.Parse("transactions?segment=out&period=this-month"));

        Assert.Equal(2, model.SegmentIndex);
        Assert.Equal(TransactionSegment.MoneyOut, model.Filter.Segment);
        Assert.Equal(PeriodChoice.ThisMonth, model.Filter.Period);
        Assert.Equal("Add expense", model.FabText);
        Assert.All(model.Days.SelectMany(d => d.Rows), r => Assert.False(r.Entry.IsRevenue));
    }

    [Fact]
    public void ComingBackFromADetailKeepsTheSearch()
    {
        var (model, _, _) = Create();
        var request = RouteRequest.Parse("transactions");
        model.OnNavigatedTo(request);
        model.SearchText = "computehub";

        model.OnNavigatedTo(request);

        Assert.Equal("computehub", model.Filter.Search);
    }

    [Fact]
    public void ANewRouteStartsFresh()
    {
        var (model, _, _) = Create();
        model.OnNavigatedTo(RouteRequest.Parse("transactions"));
        model.SearchText = "computehub";

        model.OnNavigatedTo(RouteRequest.Parse("transactions?segment=in"));

        Assert.Equal(string.Empty, model.Filter.Search);
        Assert.Equal(TransactionSegment.MoneyIn, model.Filter.Segment);
    }

    [Fact]
    public void ASearchWithNoMatchesSaysSoAndOffersToClear()
    {
        var (model, _, _) = Create();

        model.SearchText = "zzz";

        Assert.Equal(TransactionListState.NoResults, model.State);
        Assert.Contains("zzz", model.EmptyTitle);
        Assert.Equal("Clear search", model.ClearActionText);
        model.ClearActionCommand.Execute(null);
        Assert.Equal(TransactionListState.List, model.State);
    }

    [Fact]
    public void FiltersThatMatchNothingOfferToClear()
    {
        var (model, _, _) = Create();

        model.OnNavigatedTo(RouteRequest.Parse("transactions?segment=in&receipt=with"));

        Assert.Equal(TransactionListState.Filtered, model.State);
        Assert.Equal("Clear filters", model.ClearActionText);
    }

    [Fact]
    public void AnEmptyCompanyOffersToAdd()
    {
        var books = Books();
        books.Lists.Transactions.Clear();
        var (model, host, _) = Create(books);
        model.OnNavigatedTo(RouteRequest.Parse("transactions?segment=out"));

        Assert.Equal(TransactionListState.NothingYet, model.State);
        Assert.Equal("Add expense", model.EmptyActionText);
        model.EmptyActionCommand.Execute(null);
        Assert.Equal(Routes.NewExpense, Assert.Single(host.Opened));
    }

    [Fact]
    public void BeforeTheFirstCopyItSaysTheBooksAreOnTheirWay()
    {
        var books = new FakeBooks(null);
        var model = new TransactionsViewModel(new FakeBooksHub(books), new RecordingHost(), Clock);

        Assert.Equal(TransactionListState.FirstSync, model.State);
        Assert.Equal("Your books are on their way", model.EmptyTitle);
    }

    [Fact]
    public async Task AddOnAllAsksExpenseOrRevenue()
    {
        var (model, host, _) = Create();
        host.AddAnswer = Routes.NewRevenue;

        await model.AddCommand.ExecuteAsync(null);

        Assert.Equal(1, host.AddAsked);
        Assert.Equal(Routes.NewRevenue, Assert.Single(host.Opened));
    }

    [Fact]
    public async Task AddOnMoneyInGoesStraightToRevenue()
    {
        var (model, host, _) = Create();
        model.OnNavigatedTo(RouteRequest.Parse("transactions?segment=in"));

        await model.AddCommand.ExecuteAsync(null);

        Assert.Equal(0, host.AddAsked);
        Assert.Equal(Routes.NewRevenue, Assert.Single(host.Opened));
    }

    [Fact]
    public void RowsOpenTheBookedRecordOrThePhoneItem()
    {
        var (model, host, books) = Create();
        books.SetPending([Item(books, "phone-1", PendingState.Rejected, Data(Today, "Lakeside", 12m), code: PhoneOpCodes.NotFound)]);

        var rows = model.Days.SelectMany(d => d.Rows).ToList();
        model.OpenRowCommand.Execute(rows.First(r => r.Entry.Pending is not null));
        model.OpenRowCommand.Execute(rows.First(r => r.Entry.Booked?.Id == "PUR-10"));

        Assert.Equal([Routes.Pending("phone-1"), Routes.Transaction("PUR-10")], host.Opened);
    }

    [Fact]
    public void NewPhoneItemsShowUpWithoutReopening()
    {
        var (model, _, books) = Create();

        books.Put(Item(books, "phone-2", PendingState.Ready, Data(Today, "Valley Home Hardware", 242.40m)));

        Assert.Equal(Today, model.Days[0].Date);
        Assert.Equal("Valley Home Hardware", model.Days[0].Rows[0].Title);
        Assert.Contains("1 not in your books yet", model.Summary);
    }

    [Fact]
    public void ACounterpartyArgumentShowsARemovableChip()
    {
        var (model, _, _) = Create();

        model.OnNavigatedTo(RouteRequest.Parse("transactions?counterparty=SUP-2"));

        Assert.Equal("ComputeHub Distributors", model.CounterpartyText);
        Assert.All(model.Days.SelectMany(d => d.Rows), r => Assert.Equal("SUP-2", r.Entry.CounterpartyId));
        model.ClearCounterpartyCommand.Execute(null);
        Assert.Null(model.CounterpartyText);
    }

    [Fact]
    public async Task TheFiltersSheetAppliesWhatItReturns()
    {
        var (model, host, _) = Create();
        host.FiltersAnswer = model.Filter with { Category = "Services" };

        await model.OpenFiltersCommand.ExecuteAsync(null);

        Assert.Equal("Services", model.CategoryText);
        Assert.True(model.CategorySet);
        Assert.Equal("Filters \u00B7 1", model.FiltersText);
    }

    [Fact]
    public void CategoriesComeFromTheTransactionsShown()
    {
        var (model, _, _) = Create();
        model.OnNavigatedTo(RouteRequest.Parse("transactions?segment=in"));

        Assert.Equal(["Services"], model.Categories().Select(c => c.Name));
    }
}
