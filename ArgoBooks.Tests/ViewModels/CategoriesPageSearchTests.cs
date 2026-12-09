using System.Reflection;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class CategoriesPageSearchTests : ModalViewModelTestBase
{
    [Fact]
    public void Search_MatchingOnlyASubcategory_ShowsItsParentsName()
    {
        Company.Categories.Add(new Category { Id = "CAT-1", Name = "Office", Type = CategoryType.Expense });
        Company.Categories.Add(new Category { Id = "CAT-2", Name = "Stationery", ParentId = "CAT-1", Type = CategoryType.Expense });
        var page = new CategoriesPageViewModel();

        page.SearchQuery = "Stationery";
        // The page filters after a typing pause, so the test runs the filter itself.
        typeof(CategoriesPageViewModel).GetMethod("FilterCategories", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);

        var row = Assert.Single(page.ExpenseCategories);
        Assert.Equal("Office", row.ParentName);
        page.Cleanup();
    }
}
