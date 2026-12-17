using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// The ways into the Loans page: the sidebar, the Ctrl+K palette and its record search.
/// </summary>
public class LoanNavigationTests : ModalViewModelTestBase
{
    [Fact]
    public void Sidebar_ListsLoansAfterOwnerMoney()
    {
        var sidebar = new SidebarViewModel();

        var pages = sidebar.ExpenseItems.Select(i => i.PageName).ToList();
        var ownerMoney = pages.IndexOf(PageNames.OwnerMoney);

        Assert.True(ownerMoney >= 0);
        var item = sidebar.ExpenseItems[ownerMoney + 1];
        Assert.Equal(PageNames.Loans, item.PageName);
        Assert.Equal("Loans", item.Text);
        Assert.True(item.IsVisible);
    }

    [Fact]
    public void LoansPage_IsRegistered()
    {
        Assert.Contains(PageNames.Loans, NavigationRouteTests.Registered());
    }

    [Fact]
    public void NavigationTarget_ParsesLoanTargets()
    {
        Assert.Equal(NavigationTarget.NewLoan, NavigationTargetExtensions.ParseNavigationTarget("NewLoan"));
        Assert.Equal(NavigationTarget.RecordLoanPayment, NavigationTargetExtensions.ParseNavigationTarget("RecordLoanPayment"));
    }

    [Fact]
    public void QuickActions_GoToLoans()
    {
        var palette = new QuickActionsViewModel();

        var item = Assert.Single(palette.NavigationItems, i => i.Title == "Loans");
        Assert.Equal(PageNames.Loans, item.NavigationTarget);
        Assert.Equal(PageNames.Loans, item.PageName);
    }

    [Theory]
    [InlineData("New Loan", "NewLoan")]
    [InlineData("Record Loan Payment", "RecordLoanPayment")]
    public void QuickActions_OfferNewLoanAndRecordPayment(string title, string target)
    {
        var navigation = new NavigationService();
        string? openedPage = null;
        navigation.Navigated += (_, e) => openedPage = e.PageName;
        var palette = new QuickActionsViewModel(navigation);
        QuickActionEventArgs? requested = null;
        palette.ActionRequested += (_, e) => requested = e;

        var item = Assert.Single(palette.QuickActions, i => i.Title == title);
        palette.ExecuteActionCommand.Execute(item);

        Assert.Equal(PageNames.Loans, openedPage);
        Assert.NotNull(requested);
        Assert.Equal(target, requested.NavigationTarget);
        Assert.Equal(QuickActionName.OpenAddModal, QuickActionNameExtensions.ParseQuickActionName(requested.ActionName));
    }

    [Theory]
    [InlineData("LOAN-00007")]
    [InlineData("Truck loan")]
    [InlineData("Northern Credit Union")]
    public async Task QuickActions_FindALoanByLender(string query)
    {
        Company.Loans.Add(new Loan
        {
            Id = "LOAN-00007", Name = "Truck loan", Lender = "Northern Credit Union",
            Currency = Company.Settings.Localization.Currency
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

        var result = Assert.Single(palette.SearchResults, r => r.NavigationTarget == PageNames.Loans);
        Assert.Equal("LOAN-00007", result.EntityId);
    }
}
