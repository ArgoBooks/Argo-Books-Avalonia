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
}
