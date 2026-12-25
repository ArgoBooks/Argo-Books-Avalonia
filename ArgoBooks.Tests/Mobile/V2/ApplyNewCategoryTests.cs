using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;
using Xunit;

namespace ArgoBooks.Tests.Mobile.V2;

/// <summary>An expense or revenue the phone files under a category it named is booked under that category, made once.</summary>
public class ApplyNewCategoryTests
{
    private static TransactionAddData InCategory(string name, bool withLines = false)
    {
        var data = ApplyKit.Purchase();
        data.NewCategoryName = name;
        data.Receipt = null;
        if (!withLines)
            data.Lines = [];
        return data;
    }

    private static Product ProductOf(CompanyData data, Transaction txn) => data.GetProduct(Assert.Single(txn.LineItems).ProductId!)!;

    [Fact]
    public void ANewCategoryIsMadeWithAProductNamedAfterIt()
    {
        var data = ApplyKit.Company();

        var batch = ApplyKit.Apply(data, ApplyKit.Item(1, ApplyKit.Op(PhoneOpKinds.ExpenseAdd, InCategory("  Office supplies "))));

        Assert.Equal(PhoneItemOutcome.Booked, Assert.Single(batch.Items).Outcome);
        var category = Assert.Single(data.Categories);
        Assert.Equal("Office supplies", category.Name);
        Assert.Equal(CategoryType.Expense, category.Type);
        var product = ProductOf(data, Assert.Single(data.Expenses));
        Assert.Equal("Office supplies", product.Name);
        Assert.Equal(category.Id, product.CategoryId);
        Assert.Equal(CategoryType.Expense, product.Type);
    }

    [Fact]
    public void AnExistingCategoryOfTheSameNameInAnotherCaseIsReused()
    {
        var data = ApplyKit.Company();
        data.Categories.Add(new Category { Id = "CAT-EXP-001", Name = "Office Supplies", Type = CategoryType.Expense });
        data.Categories.Add(new Category { Id = "CAT-REV-001", Name = "office supplies", Type = CategoryType.Revenue });
        data.Products.Add(new Product { Id = "PRD-001", Name = "Office Supplies", CategoryId = "CAT-EXP-001", Type = CategoryType.Expense });

        ApplyKit.Apply(data, ApplyKit.Item(1, ApplyKit.Op(PhoneOpKinds.ExpenseAdd, InCategory("office supplies"))));

        Assert.Equal(2, data.Categories.Count);
        Assert.Single(data.Products);
        Assert.Equal("PRD-001", ProductOf(data, Assert.Single(data.Expenses)).Id);
    }

    [Fact]
    public void AnExistingCategoryWithoutItsOwnProductGetsOne()
    {
        var data = ApplyKit.Company();
        data.Categories.Add(new Category { Id = "CAT-REV-001", Name = "Consulting", Type = CategoryType.Revenue });
        data.Products.Add(new Product { Id = "PRD-001", Name = "Strategy day", CategoryId = "CAT-REV-001", Type = CategoryType.Revenue });

        ApplyKit.Apply(data, ApplyKit.Item(1, ApplyKit.Op(PhoneOpKinds.RevenueAdd, InCategory("CONSULTING"))));

        Assert.Single(data.Categories);
        var product = ProductOf(data, Assert.Single(data.Revenues));
        Assert.Equal("Consulting", product.Name);
        Assert.Equal("CAT-REV-001", product.CategoryId);
        Assert.Equal(CategoryType.Revenue, product.Type);
    }

    [Fact]
    public void TwoEntriesNamingTheSameNewCategoryShareOneCategory()
    {
        var data = ApplyKit.Company();
        var first = ApplyKit.Op(PhoneOpKinds.ExpenseAdd, InCategory("Fuel"));
        var second = ApplyKit.Op(PhoneOpKinds.ExpenseAdd, InCategory("fuel "));

        ApplyKit.Apply(data, ApplyKit.Item(1, first), ApplyKit.Item(2, second));
        ApplyKit.Apply(data, ApplyKit.Item(3, ApplyKit.Op(PhoneOpKinds.ExpenseAdd, InCategory("FUEL"))));

        Assert.Single(data.Categories);
        Assert.Single(data.Products);
        Assert.Equal(3, data.Expenses.Count);
        Assert.All(data.Expenses, e => Assert.Equal(data.Products[0].Id, Assert.Single(e.LineItems).ProductId));
    }

    [Fact]
    public void LinesWithoutTheirOwnProductAreFiledUnderTheNewCategory()
    {
        var data = ApplyKit.Company();

        ApplyKit.Apply(data, ApplyKit.Item(1, ApplyKit.Op(PhoneOpKinds.ExpenseAdd, InCategory("Office supplies", withLines: true))));

        var expense = Assert.Single(data.Expenses);
        var line = Assert.Single(expense.LineItems);
        Assert.Equal("Printer paper", line.Description);
        Assert.Equal("Office supplies", data.GetProduct(line.ProductId!)!.Name);
        Assert.Single(data.Products);
    }

    [Fact]
    public void APickedProductWinsOverTheNewCategoryName()
    {
        var data = ApplyKit.Company();
        data.Categories.Add(new Category { Id = "CAT-EXP-001", Name = "Travel", Type = CategoryType.Expense });
        data.Products.Add(new Product { Id = "PRD-001", Name = "Travel", CategoryId = "CAT-EXP-001", Type = CategoryType.Expense });
        var purchase = InCategory("Fuel");
        purchase.ProductId = "PRD-001";

        ApplyKit.Apply(data, ApplyKit.Item(1, ApplyKit.Op(PhoneOpKinds.ExpenseAdd, purchase)));

        Assert.Single(data.Categories);
        Assert.Equal("PRD-001", ProductOf(data, Assert.Single(data.Expenses)).Id);
    }

    [Fact]
    public void ThePayloadLeavesTheNameOutWhenThereIsNone()
    {
        var json = System.Text.Encoding.UTF8.GetString(SyncJson.Serialize(ApplyKit.Purchase()));

        Assert.DoesNotContain("newCategoryName", json);
        Assert.Contains("\"newCategoryName\":\"Fuel\"", System.Text.Encoding.UTF8.GetString(SyncJson.Serialize(InCategory("Fuel"))));
    }

    [Fact]
    public void TheSnapshotSaysThisComputerTakesNewCategories()
    {
        var snapshot = SnapshotBuilderV2.Build(ApplyKit.Company(), SnapshotV2TestSupport.Context());

        Assert.True(snapshot.Capabilities.NewCategories);
    }
}
