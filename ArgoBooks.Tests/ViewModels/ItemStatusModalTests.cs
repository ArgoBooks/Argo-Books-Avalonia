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
}
