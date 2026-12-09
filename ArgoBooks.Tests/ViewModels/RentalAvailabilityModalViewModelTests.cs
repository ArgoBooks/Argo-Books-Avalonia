using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.Rentals;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// What the availability calendar counts as out on each day.
/// </summary>
public class RentalAvailabilityModalViewModelTests : ModalViewModelTestBase
{
    [Fact]
    public void ARentalReturnedToday_IsNotCountedAsOutToday()
    {
        Company.Inventory.Add(new InventoryItem { Id = "INV-1", ProductId = "P1", InStock = 5 });
        Company.RentalInventory.Add(new RentalItem { Id = "RI-1", InventoryItemId = "INV-1", DailyRate = 10m });
        Company.Rentals.Add(new RentalRecord
        {
            Id = "RNT-1", CustomerId = "CUST-1", Status = RentalStatus.Returned,
            StartDate = DateTime.Today.AddDays(-3), DueDate = DateTime.Today.AddDays(2), ReturnDate = DateTime.Today,
            LineItems = [new RentalLineItem { RentalItemId = "RI-1", Quantity = 2, RateType = RateType.Daily, RateAmount = 10m }]
        });
        var vm = new RentalAvailabilityModalViewModel();

        vm.OpenForItem(new RentalItemDisplayItem { Id = "RI-1", Name = "Ladder", InStock = 5 });

        Assert.Equal((5, 0, 5), (vm.TotalQty, vm.RentedNow, vm.FreeNow));
        Assert.Equal(0, vm.Days.Single(d => d.Date == DateTime.Today).RentedCount);
    }
}
