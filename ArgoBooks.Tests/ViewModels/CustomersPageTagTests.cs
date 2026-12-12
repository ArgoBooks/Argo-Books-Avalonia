using System.Collections.Specialized;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class CustomersPageTagTests : ModalViewModelTestBase
{
    private (CustomersPageViewModel Page, CustomerModalsViewModel Modals) Wired()
    {
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Flagged", Tags = ["Red Flag", "2026"] });
        Company.Customers.Add(new Customer { Id = "CUS-2", Name = "Favourite", Tags = ["Green Flag"] });
        Company.Customers.Add(new Customer { Id = "CUS-3", Name = "Plain" });
        Company.Settings.CustomerTagColors["Red Flag"] = CustomerTagColor.Red;

        var page = new CustomersPageViewModel();
        var modals = new CustomerModalsViewModel();

        // The page subscribes through the app shell, which tests don't build.
        modals.FiltersApplied += page.OnFiltersApplied;
        modals.FiltersCleared += page.OnFiltersCleared;
        return (page, modals);
    }

    private static List<string> Names(CustomersPageViewModel page) => [.. page.Customers.Select(c => c.Name).Order()];

    [Fact]
    public void Search_FindsCustomersByTag()
    {
        var (page, _) = Wired();

        page.SearchQuery = "red flag";
        // The page filters after a typing pause, so the test runs the filter itself.
        page.FilterCustomers();

        // Search forgives typos, so a close tag such as Green Flag may follow the exact one.
        var names = page.Customers.Select(c => c.Name).ToList();
        Assert.Equal("Flagged", names[0]);
        Assert.DoesNotContain("Plain", names);
        page.Cleanup();
    }

    [Fact]
    public void TagFilter_ShowsOnlyThatTag_AndCountsAsAFilter()
    {
        var (page, modals) = Wired();
        modals.OpenFilterModal();

        modals.FilterTag = "red flag";
        modals.ApplyFiltersCommand.Execute(null);

        Assert.Equal(["Flagged"], Names(page));
        Assert.Equal(1, modals.ActiveFilterCount);

        modals.ClearFiltersCommand.Execute(null);
        Assert.Equal(["Favourite", "Flagged", "Plain"], Names(page));
        page.Cleanup();
    }

    [Fact]
    public void TagFilterOptions_AreTheTagsInUseAlphabetically()
    {
        var (page, modals) = Wired();

        modals.OpenFilterModal();

        Assert.Equal(["All", "2026", "Green Flag", "Red Flag"],
            modals.TagFilterOptions.Select(o => o is TagChip chip ? chip.Name : (string)o));
        Assert.True(modals.TagFilterOptions.OfType<TagChip>().Single(c => c.Name == "Red Flag").IsRed);
        page.Cleanup();
    }

    [Fact]
    public void ChoosingATagInTheDropdown_SetsTheFilter()
    {
        var (page, modals) = Wired();
        modals.OpenFilterModal();

        modals.SelectedTagFilterOption = modals.TagFilterOptions.OfType<TagChip>().Single(c => c.Name == "Green Flag");

        Assert.Equal("Green Flag", modals.FilterTag);
        page.Cleanup();
    }

    [Fact]
    public void EmptiedDropdownChoice_KeepsTheTagFilter()
    {
        var (page, modals) = Wired();
        modals.OpenFilterModal();
        modals.FilterTag = "Red Flag";
        modals.ApplyFiltersCommand.Execute(null);

        modals.SelectedTagFilterOption = null;

        Assert.Equal("Red Flag", modals.FilterTag);
        page.Cleanup();
    }

    [Fact]
    public void ReopeningTheFilterWindow_KeepsTheAppliedTagChosen()
    {
        var (page, modals) = Wired();
        // The window's dropdown empties its choice whenever its list is refilled.
        modals.TagFilterOptions.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Reset)
                modals.SelectedTagFilterOption = null;
        };
        modals.OpenFilterModal();
        modals.SelectedTagFilterOption = modals.TagFilterOptions.OfType<TagChip>().Single(c => c.Name == "Red Flag");
        modals.ApplyFiltersCommand.Execute(null);

        modals.OpenFilterModal();
        modals.ApplyFiltersCommand.Execute(null);

        Assert.Equal("Red Flag", Assert.IsType<TagChip>(modals.SelectedTagFilterOption).Name);
        Assert.Equal(["Flagged"], Names(page));
        page.Cleanup();
    }

    [Fact]
    public void DisplayItem_CarriesTagsWithTheirColors()
    {
        var (page, _) = Wired();

        var flagged = page.Customers.Single(c => c.Name == "Flagged");
        Assert.Equal(CustomerTagColor.Red, flagged.Tags[0].Color);
        Assert.Equal("Red Flag, 2026", flagged.TagsTooltip);
        Assert.False(page.Customers.Single(c => c.Name == "Plain").HasTags);
        page.Cleanup();
    }
}
