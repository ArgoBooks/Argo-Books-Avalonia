using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The Lost / Damaged form the Expenses and Revenue pages open, where some or all of a row is marked lost or damaged.</summary>
public class ItemStatusModalTests : ModalViewModelTestBase
{
    // Escape closes the form without its Cancel button, so opening it again must start without the last reason error.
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

    // Five chairs at 50 and two boxes of paper at 10, plus 13% tax.
    private Expense Chairs()
    {
        var purchase = new Expense
        {
            Id = "PUR-2026-00001", Date = DateTime.Today, OriginalCurrency = "USD",
            Amount = 270m, TaxAmount = 35.10m, Total = 305.10m, TotalUSD = 305.10m,
            LineItems =
            [
                new LineItem { Description = "Chair", Quantity = 5, UnitPrice = 50m },
                new LineItem { Description = "Paper", Quantity = 2, UnitPrice = 10m }
            ]
        };
        Company.Expenses.Add(purchase);
        return purchase;
    }

    private static ExpenseModalsViewModel OpenLost(Expense purchase)
    {
        var vm = new ExpenseModalsViewModel();
        vm.OpenMarkAsLostDamagedModal(new ExpenseDisplayItem { Id = purchase.Id });
        vm.SelectedItemStatusReason = "Damaged in transit";
        return vm;
    }

    [Fact]
    public void Opening_ListsEachLine_WithAllThatIsLeftChosen()
    {
        var purchase = Chairs();
        var vm = OpenLost(purchase);

        Assert.Equal([5m, 2m], vm.LostLines.Select(l => l.Quantity!.Value));
        Assert.Equal("5 bought", vm.LostLines[0].Detail);

        vm.CloseItemStatusModalCommand.Execute(null);
        vm.OpenUndoLostDamagedModal(new ExpenseDisplayItem { Id = purchase.Id });
        Assert.Empty(vm.LostLines);
    }

    [Fact]
    public void MarkingOneChairOfFive_RecordsThatPart_AndLeavesTheRestToReturn()
    {
        var purchase = Chairs();
        var vm = OpenLost(purchase);
        vm.LostLines[0].Quantity = 1;
        vm.LostLines[1].Quantity = 0;

        vm.ConfirmItemStatusCommand.Execute(null);

        var loss = Assert.Single(Company.LostDamaged);
        Assert.Equal((1m, 50m, 0), (loss.Quantity, loss.ValueLost, loss.LineIndex));
        Assert.False(vm.IsItemStatusModalOpen);

        var page = new ExpensesPageViewModel();
        var row = page.Expenses.Single();
        Assert.True(row.IsLostDamaged);
        Assert.True(row.CanMarkAsReturned);
        Assert.True(row.CanMarkAsLostDamaged);
        page.Cleanup();

        var returns = new ReturnsModalsViewModel();
        returns.OpenRecordReturnModal(purchase, ["Defective"]);
        Assert.Equal([4m, 2m], returns.ReturnLines.Select(l => l.Quantity!.Value));
        Assert.Equal("1 of 5 returned or lost already", returns.ReturnLines[0].Detail);

        Undo();
        Assert.Empty(Company.LostDamaged);
        Redo();
        Assert.Same(loss, Assert.Single(Company.LostDamaged));
    }

    [Fact]
    public void AQuantityAboveWhatIsLeft_ShowsTheLimit_AndRecordsNothing()
    {
        var vm = OpenLost(Chairs());
        vm.LostLines[0].Quantity = 6;

        Assert.Equal("Only 5 left to mark as lost or damaged.", vm.LostLines[0].QuantityError);
        vm.ConfirmItemStatusCommand.Execute(null);

        Assert.Empty(Company.LostDamaged);
        Assert.True(vm.IsItemStatusModalOpen);
    }

    [Fact]
    public void NoQuantity_AsksForOne_AndRecordsNothing()
    {
        var vm = OpenLost(Chairs());
        vm.LostLines[0].Quantity = 0;
        vm.LostLines[1].Quantity = null;

        vm.ConfirmItemStatusCommand.Execute(null);

        Assert.NotNull(vm.LostQuantityError);
        Assert.Empty(Company.LostDamaged);
    }

    // Some countries take back the tax claimed on stolen goods only, so theft is a reason of its own.
    [Fact]
    public void Stolen_IsAReason_AndIsRecordedAsTheft()
    {
        var purchase = Chairs();
        var vm = OpenLost(purchase);
        Assert.Contains("Stolen", vm.LostDamagedReasonOptions);
        vm.SelectedItemStatusReason = "Stolen";

        vm.ConfirmItemStatusCommand.Execute(null);

        Assert.All(Company.LostDamaged, l => Assert.Equal(LostDamagedReason.Stolen, l.Reason));
    }

    [Fact]
    public void LosingBoughtStock_TakesItOut_AndUndoAndRedoMoveItWithTheLoss()
    {
        Company.Products.Add(new Product { Id = "PRD-1", Name = "Chair", TrackInventory = true });
        Company.Locations.Add(new Location { Id = "LOC-1", Name = "Main" });
        var chairs = new InventoryItem { Id = "INV-ITM-001", ProductId = "PRD-1", LocationId = "LOC-1" };
        Company.Inventory.Add(chairs);
        var purchase = Chairs();
        purchase.LineItems[0].ProductId = "PRD-1";
        InventoryStockService.Apply(Company, purchase.LineItems, purchase, isPurchase: true);
        var vm = OpenLost(purchase);
        vm.LostLines[0].Quantity = 2;
        vm.LostLines[1].Quantity = 0;

        vm.ConfirmItemStatusCommand.Execute(null);
        Assert.Equal(3m, chairs.InStock);

        Undo();
        Assert.Equal(5m, chairs.InStock);
        Redo();
        Assert.Equal(3m, chairs.InStock);

        vm.OpenUndoLostDamagedModal(new ExpenseDisplayItem { Id = purchase.Id });
        vm.SelectedItemStatusReason = "Item found";
        vm.ConfirmItemStatusCommand.Execute(null);
        Assert.Equal(5m, chairs.InStock);
        Undo();
        Assert.Equal(3m, chairs.InStock);
    }

    [Fact]
    public void UndoingTheStatus_TakesBackEveryLossOfTheRow_AndUndoPutsThemBack()
    {
        var purchase = Chairs();
        var vm = OpenLost(purchase);
        vm.LostLines[0].Quantity = 1;
        vm.ConfirmItemStatusCommand.Execute(null);
        vm = OpenLost(purchase);
        vm.LostLines[0].Quantity = 1;
        vm.ConfirmItemStatusCommand.Execute(null);
        Assert.Equal(3, Company.LostDamaged.Count);

        vm.OpenUndoLostDamagedModal(new ExpenseDisplayItem { Id = purchase.Id });
        vm.SelectedItemStatusReason = "Item found";
        vm.ConfirmItemStatusCommand.Execute(null);
        Assert.Empty(Company.LostDamaged);

        Undo();
        Assert.Equal(3, Company.LostDamaged.Count);
    }
}
