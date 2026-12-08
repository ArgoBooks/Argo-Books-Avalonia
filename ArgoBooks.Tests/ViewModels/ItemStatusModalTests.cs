using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// Escape and a click beside the dialog close it without its Cancel button, so opening it again
/// has to start without the last attempt's "Please select a reason".
/// </summary>
public class ItemStatusModalTests : ModalViewModelTestBase
{
    [Fact]
    public void ReopeningAfterEscape_ShowsNoReasonError()
    {
        var vm = new ExpenseModalsViewModel();
        var item = new ExpenseDisplayItem { Id = "PUR-2026-00001" };
        vm.OpenMarkAsLostDamagedModal(item);
        vm.ConfirmItemStatusCommand.Execute(null);
        Assert.True(vm.HasItemStatusReasonError);

        vm.IsItemStatusModalOpen = false;
        vm.OpenMarkAsLostDamagedModal(item);

        Assert.False(vm.HasItemStatusReasonError);
        Assert.Equal(string.Empty, vm.ItemStatusReasonErrorMessage);
    }

    // The loss list, its filters and the charts all read this as a local date.
    [Fact]
    public void MarkingLost_DatesTheLossInLocalTime()
    {
        Company.Expenses.Add(new Expense { Id = "PUR-2026-00001", Date = DateTime.Today, Quantity = 1, Total = 50m });
        var vm = new ExpenseModalsViewModel();
        vm.OpenMarkAsLostDamagedModal(new ExpenseDisplayItem { Id = "PUR-2026-00001" });
        vm.SelectedItemStatusReason = "Lost";

        vm.ConfirmItemStatusCommand.Execute(null);

        var loss = Assert.Single(Company.LostDamaged);
        Assert.Equal(DateTimeKind.Local, loss.DateDiscovered.Kind);
        Assert.Equal(DateTime.Today, loss.DateDiscovered.Date);
    }

    // The goods are what was lost, so the tax, shipping and fees paid with them stay out of the value.
    [Fact]
    public void MarkingAPurchaseLost_ValuesItBeforeTax_AndKeepsAFractionalQuantity()
    {
        Company.Expenses.Add(new Expense
        {
            Id = "PUR-2026-00001", Date = DateTime.Today, Quantity = 2.5m, UnitPrice = 20m, Amount = 50m,
            TaxAmount = 6.5m, ShippingCost = 10m, Fee = 3m, Total = 69.5m
        });
        var vm = new ExpenseModalsViewModel();
        vm.OpenMarkAsLostDamagedModal(new ExpenseDisplayItem { Id = "PUR-2026-00001" });
        vm.SelectedItemStatusReason = "Lost";

        vm.ConfirmItemStatusCommand.Execute(null);

        var loss = Assert.Single(Company.LostDamaged);
        Assert.Equal(50m, loss.ValueLost);
        Assert.Equal(2.5m, loss.Quantity);
    }
}
