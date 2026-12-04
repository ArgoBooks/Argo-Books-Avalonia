using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// A loss recorded against a purchase counts in the loss reports, so deleting the purchase takes the
/// loss with it, and undoing the delete puts both back.
/// </summary>
public class LostDamagedDeleteTests : ModalViewModelTestBase
{
    private Expense LostPurchase()
    {
        var expense = new Expense { Id = "EXP-1", Amount = 50m, Total = 50m };
        Company.Expenses.Add(expense);
        Company.LostDamaged.Add(new LostDamaged { Id = "LOS-1", InventoryItemId = "EXP-1", ValueLost = 50m });
        return expense;
    }

    [Fact]
    public void DeletingALostPurchase_TakesItsLossWithIt_AndUndoPutsItBack()
    {
        LostPurchase();

        new ExpenseModalsViewModel().DeleteExpense("EXP-1");

        Assert.Empty(Company.LostDamaged);

        Undo();

        Assert.Single(Company.Expenses);
        Assert.Equal("EXP-1", Assert.Single(Company.LostDamaged).InventoryItemId);
    }

    [Fact]
    public void DeletingLostPurchasesTogether_TakesTheirLossesWithThem_AndUndoPutsThemBack()
    {
        LostPurchase();

        new ExpenseModalsViewModel().DeleteMany(["EXP-1"]);

        Assert.Empty(Company.LostDamaged);

        Undo();

        Assert.Single(Company.LostDamaged);
    }
}
