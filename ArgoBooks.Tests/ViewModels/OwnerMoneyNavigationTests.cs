using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// The ways into the Owner Money page: the sidebar, the Ctrl+K palette and its record search.
/// </summary>
public class OwnerMoneyNavigationTests : ModalViewModelTestBase
{
    [Fact]
    public void Sidebar_ListsOwnerMoneyAfterExpenses()
    {
        var sidebar = new SidebarViewModel();

        var pages = sidebar.ExpenseItems.Select(i => i.PageName).ToList();
        var expenses = pages.IndexOf(PageNames.Expenses);

        Assert.True(expenses >= 0);
        var item = sidebar.ExpenseItems[expenses + 1];
        Assert.Equal(PageNames.OwnerMoney, item.PageName);
        Assert.Equal("Owner Money", item.Text);
        Assert.True(item.IsVisible);
    }

    [Fact]
    public void OwnerMoneyPage_IsRegistered()
    {
        Assert.Contains(PageNames.OwnerMoney, NavigationRouteTests.Registered());
    }

    [Fact]
    public void NavigationTarget_ParsesOwnerMoneyTargets()
    {
        Assert.Equal(NavigationTarget.OwnerMoneyIn, NavigationTargetExtensions.ParseNavigationTarget("OwnerMoneyIn"));
        Assert.Equal(NavigationTarget.OwnerMoneyOut, NavigationTargetExtensions.ParseNavigationTarget("OwnerMoneyOut"));
    }

    [Fact]
    public void QuickActions_GoToOwnerMoney()
    {
        var palette = new QuickActionsViewModel();

        var item = Assert.Single(palette.NavigationItems, i => i.Title == "Owner Money");
        Assert.Equal(PageNames.OwnerMoney, item.NavigationTarget);
        Assert.Equal(PageNames.OwnerMoney, item.PageName);
    }

    [Theory]
    [InlineData("Money In", "OwnerMoneyIn")]
    [InlineData("Money Out", "OwnerMoneyOut")]
    public void QuickActions_OfferMoneyInAndMoneyOut(string title, string target)
    {
        var navigation = new NavigationService();
        string? openedPage = null;
        navigation.Navigated += (_, e) => openedPage = e.PageName;
        var palette = new QuickActionsViewModel(navigation);
        QuickActionEventArgs? requested = null;
        palette.ActionRequested += (_, e) => requested = e;

        var item = Assert.Single(palette.QuickActions, i => i.Title == title);
        palette.ExecuteActionCommand.Execute(item);

        Assert.Equal(PageNames.OwnerMoney, openedPage);
        Assert.NotNull(requested);
        Assert.Equal(target, requested.NavigationTarget);
        Assert.Equal(QuickActionName.OpenAddModal, QuickActionNameExtensions.ParseQuickActionName(requested.ActionName));
    }

    [Theory]
    [InlineData("OWN-00007")]
    [InlineData("personal savings")]
    public async Task QuickActions_SearchFindsOwnerMoneyByIdOrDescription(string query)
    {
        Company.OwnerMoney.Add(new OwnerMoneyEntry
        {
            Id = "OWN-00007", Direction = OwnerMoneyDirection.In, Amount = 250m, Date = DateTime.Today,
            Description = "Transfer from personal savings", Currency = Company.Settings.Localization.Currency
        });
        var palette = new QuickActionsViewModel();

        var searched = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        palette.SearchQuery = query;
        // Setting the query raises this at once with no results, so listening starts afterwards and only the delayed record search, which raises it after filling the results, can end the wait.
        palette.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(QuickActionsViewModel.HasSearchResults))
                searched.TrySetResult();
        };
        await searched.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var result = Assert.Single(palette.SearchResults, r => r.NavigationTarget == PageNames.OwnerMoney);
        Assert.Equal("OWN-00007", result.EntityId);
    }
}
