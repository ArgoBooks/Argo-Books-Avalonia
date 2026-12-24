using ArgoBooks.Mobile.UI.Features.Home;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Xunit;
using static ArgoBooks.Mobile.Tests.Features.Home.HomeTestBooks;
using ArgoBooks.Mobile.Tests.UI;

namespace ArgoBooks.Mobile.Tests.Features.Home;

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class HomeSearchTests
{
    public HomeSearchTests() => UseTestApp();

    private static IReadOnlyList<SearchGroup> Find(string query, params PendingItem[] pending) => HomeSearch.Find(Make(), pending, query, Today);

    [Fact]
    public void AnEmptyQueryFindsNothing()
    {
        Assert.Empty(Find("  "));
        Assert.Empty(HomeSearch.Find(null, [], "kim", Today));
    }

    [Fact]
    public void ANameFindsCustomersInvoicesAndTransactions()
    {
        var groups = Find("kim");

        Assert.Equal([SearchKind.Customers, SearchKind.Invoices, SearchKind.Transactions], groups.Select(g => g.Kind));
        Assert.Equal(Routes.Customer("c-1"), groups[0].Hits[0].Route);
        Assert.Equal("Owes you", groups[0].Hits[0].Meta);
    }

    [Fact]
    public void EveryWordHasToMatch()
    {
        var groups = Find("robert kim");

        Assert.DoesNotContain(groups.SelectMany(g => g.Hits), h => h.Title == "Robert Smith");
        Assert.Contains(groups.SelectMany(g => g.Hits), h => h.Title == "Robert Kim");
    }

    [Fact]
    public void PartOfAnInvoiceNumberFindsTheInvoice()
    {
        var invoices = Find("013").Single(g => g.Kind == SearchKind.Invoices);

        Assert.Equal(Routes.Invoice("inv-1"), invoices.Hits[0].Route);
        Assert.Equal("Overdue", invoices.Hits[0].PillText);
    }

    [Fact]
    public void AnAmountWithCentsMatchesToTheCent()
    {
        var hits = Find("84.20").SelectMany(g => g.Hits).ToList();

        Assert.Equal([Routes.Transaction("t-1")], hits.Select(h => h.Route));
    }

    [Fact]
    public void AWholeAmountMatchesAnyCents()
    {
        var hits = Find("$84").SelectMany(g => g.Hits).Select(h => h.Route).ToList();

        Assert.Contains(Routes.Transaction("t-1"), hits);
        Assert.Contains(Routes.Transaction("t-3"), hits);
    }

    [Fact]
    public void ItemsWaitingOnThePhoneLeadTheirGroup()
    {
        var waiting = Pending("p-1", PhoneOpKinds.ExpenseAdd, PendingState.Ready, "Staples", 12.40m);
        var draft = Pending("p-2", PhoneOpKinds.ExpenseAdd, PendingState.Draft, "Staples", 9m);

        var transactions = Find("staples", waiting, draft).Single(g => g.Kind == SearchKind.Transactions);

        Assert.Same(waiting, transactions.Hits[0].Pending);
        Assert.Equal(Routes.Pending("p-1"), transactions.Hits[0].Route);
        Assert.DoesNotContain(transactions.Hits, h => ReferenceEquals(h.Pending, draft));
    }

    [Fact]
    public void SeeAllCountsTheWholeGroup()
    {
        Assert.Equal("See all 12 transactions", HomeSearch.SeeAllText(SearchKind.Transactions, 12));
        Assert.Equal("See all 4 products and services", HomeSearch.SeeAllText(SearchKind.Products, 4));
    }
}
