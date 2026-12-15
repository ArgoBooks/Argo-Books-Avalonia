using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Rows dated in a filed sales tax period are disabled with a reason, and bulk changes leave them alone.</summary>
public class LockedRowsTests : ModalViewModelTestBase
{
    private void FileQ1() =>
        Company.SalesTaxFilings.Add(new SalesTaxFiling
        {
            Id = "STX-001", Frequency = SalesTaxFrequency.Quarterly, PeriodStart = new DateTime(2026, 1, 1),
            PeriodEnd = new DateTime(2026, 3, 31), DueDate = new DateTime(2026, 4, 30), PaidDate = new DateTime(2026, 4, 10),
            Currency = "USD", Unlocked = false
        });

    private Revenue AddSale(string id, DateTime date)
    {
        Company.Settings.Localization.Currency = "USD";
        var sale = new Revenue
        {
            Id = id, Date = date, OriginalCurrency = "USD", Amount = 50m, Subtotal = 50m, Total = 50m, TotalUSD = 50m,
            LineItems = [new LineItem { Description = "Chair", Quantity = 1, UnitPrice = 50m }]
        };
        Company.Revenues.Add(sale);
        return sale;
    }

    private Expense AddExpense(string id, DateTime date)
    {
        Company.Settings.Localization.Currency = "USD";
        var expense = new Expense
        {
            Id = id, Date = date, OriginalCurrency = "USD", Amount = 10m, Total = 10m, TotalUSD = 10m,
            LineItems = [new LineItem { Description = "Paper", Quantity = 1, UnitPrice = 10m }]
        };
        Company.Expenses.Add(expense);
        return expense;
    }

    [Fact]
    public void RevenueRow_InFiledPeriod_IsLockedWithTooltip()
    {
        FileQ1();
        AddSale("SAL-1", new DateTime(2026, 2, 10));

        var page = new RevenuePageViewModel();
        var row = page.Revenue.Single();

        Assert.True(row.IsLocked);
        Assert.Contains("Q1 2026", row.LockedTooltip);
        Assert.Equal(row.LockedTooltip, row.EditTip);
        Assert.Equal(row.LockedTooltip, row.DeleteTip);
        page.Cleanup();
    }

    [Fact]
    public void ExpenseRow_AfterThePeriod_IsNotLocked()
    {
        FileQ1();
        AddExpense("PUR-1", new DateTime(2026, 4, 10));

        var page = new ExpensesPageViewModel();
        var row = page.Expenses.Single();

        Assert.False(row.IsLocked);
        Assert.Null(row.LockedTooltip);
        Assert.Equal("Edit", row.EditTip);
        page.Cleanup();
    }

    [Fact]
    public void BulkDelete_SkipsLockedRows_AndCountsThem()
    {
        FileQ1();
        var locked = AddSale("SAL-1", new DateTime(2026, 2, 10));
        var open = AddSale("SAL-2", new DateTime(2026, 4, 10));
        var lockedExpense = AddExpense("PUR-1", new DateTime(2026, 2, 10));
        var openExpense = AddExpense("PUR-2", new DateTime(2026, 4, 10));

        var sales = new RevenueModalsViewModel().DeleteMany([locked.Id, open.Id]);
        var purchases = new ExpenseModalsViewModel().DeleteMany([lockedExpense.Id, openExpense.Id]);

        Assert.Equal((1, 1), (sales.Changed, sales.Locked));
        Assert.Equal((1, 1), (purchases.Changed, purchases.Locked));
        Assert.Equal([locked.Id], Company.Revenues.Select(r => r.Id));
        Assert.Equal([lockedExpense.Id], Company.Expenses.Select(e => e.Id));
    }
}
