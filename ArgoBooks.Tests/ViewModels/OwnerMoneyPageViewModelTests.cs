using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class OwnerMoneyPageViewModelTests : ModalViewModelTestBase
{
    private void Add(string id, OwnerMoneyDirection direction, decimal amount, DateTime date, string description = "")
        => Company.OwnerMoney.Add(new OwnerMoneyEntry
        {
            Id = id, Direction = direction, Amount = amount, Date = date, Description = description,
            Currency = Company.Settings.Localization.Currency
        });

    [Fact]
    public void Page_StatsShowThisYear()
    {
        var thisYear = new DateTime(DateTime.Today.Year, 1, 15);
        Add("OWN-00001", OwnerMoneyDirection.In, 500m, thisYear);
        Add("OWN-00002", OwnerMoneyDirection.Out, 120m, thisYear);
        Add("OWN-00003", OwnerMoneyDirection.In, 999m, thisYear.AddYears(-1));

        var page = new OwnerMoneyPageViewModel(new OwnerMoneyModalsViewModel());

        var code = CurrencyService.CurrentCurrencyCode;
        Assert.Equal(CurrencyInfo.FormatAmount(500m, code), page.MoneyInThisYear);
        Assert.Equal(CurrencyInfo.FormatAmount(120m, code), page.MoneyOutThisYear);
        Assert.Equal(CurrencyInfo.FormatAmount(380m, code), page.NetThisYear);
        page.Cleanup();
    }

    [Fact]
    public void Page_SearchFindsDescription()
    {
        Add("OWN-00001", OwnerMoneyDirection.In, 500m, DateTime.Today, "Startup loan from me");
        Add("OWN-00002", OwnerMoneyDirection.Out, 50m, DateTime.Today, "Groceries");
        var page = new OwnerMoneyPageViewModel(new OwnerMoneyModalsViewModel());

        page.SearchQuery = "loan";
        page.FilterEntries();

        Assert.Equal("OWN-00001", Assert.Single(page.Entries).Id);
        page.Cleanup();
    }

    [Fact]
    public void Page_TypeFilter_ShowsOnlyMoneyOut_AndCountsAsAFilter()
    {
        Add("OWN-00001", OwnerMoneyDirection.In, 500m, DateTime.Today);
        Add("OWN-00002", OwnerMoneyDirection.Out, 50m, DateTime.Today);
        var modals = new OwnerMoneyModalsViewModel();
        var page = new OwnerMoneyPageViewModel(modals);

        modals.OpenFilterCommand.Execute(null);
        modals.FilterType = "Money Out";
        modals.ApplyFiltersCommand.Execute(null);

        Assert.Equal("OWN-00002", Assert.Single(page.Entries).Id);
        Assert.Equal(1, modals.ActiveFilterCount);
        page.Cleanup();
    }

    [Fact]
    public void Page_BuiltWhileAFilterIsApplied_CountsIt()
    {
        Add("OWN-00001", OwnerMoneyDirection.In, 500m, DateTime.Today);
        Add("OWN-00002", OwnerMoneyDirection.Out, 50m, DateTime.Today);
        var modals = new OwnerMoneyModalsViewModel();
        modals.OpenFilterCommand.Execute(null);
        modals.FilterType = "Money Out";
        modals.ApplyFiltersCommand.Execute(null);

        var page = new OwnerMoneyPageViewModel(modals);

        Assert.Equal("OWN-00002", Assert.Single(page.Entries).Id);
        Assert.Equal(1, page.ActiveFilterCount);
        page.Cleanup();
    }
}
