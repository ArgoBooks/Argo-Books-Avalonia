using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.Rentals;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// An invoice made from a rental charged every unit at the first item's rate.
/// </summary>
public class RentalInvoiceTests : ModalViewModelTestBase
{
    [Fact]
    public void InvoiceFromRental_ChargesEachItemAtItsOwnRate_PlusExtraCharges()
    {
        Company.Customers.Add(new Customer { Id = "CUST-1", Name = "Bob" });
        foreach (var (n, name) in new[] { (1, "Ladder"), (2, "Generator") })
        {
            Company.Products.Add(new Product { Id = $"P{n}", Name = name });
            Company.Inventory.Add(new InventoryItem { Id = $"INV-{n}", ProductId = $"P{n}", InStock = 5 });
            Company.RentalInventory.Add(new RentalItem { Id = $"RI-{n}", InventoryItemId = $"INV-{n}" });
        }
        Company.Rentals.Add(new RentalRecord
        {
            Id = "RNT-1", CustomerId = "CUST-1", Status = RentalStatus.Returned,
            StartDate = DateTime.Today.AddDays(-3), DueDate = DateTime.Today, ReturnDate = DateTime.Today,
            SecurityDeposit = 40m, ExtraCharges = 15m, ExtraChargesNote = "Late", TotalCost = 225m,
            LineItems =
            [
                new RentalLineItem { RentalItemId = "RI-1", Quantity = 2, RateType = RateType.Daily, RateAmount = 10m },
                new RentalLineItem { RentalItemId = "RI-2", Quantity = 1, RateType = RateType.Daily, RateAmount = 50m }
            ]
        });

        var vm = new InvoiceModalsViewModel();
        vm.OpenCreateFromRental("RNT-1");

        Assert.Equal(new decimal?[] { 2m, 1m, 1m }, vm.LineItems.Select(li => li.Quantity));
        Assert.Equal(new[] { 60m, 150m, 15m }, vm.LineItems.Select(li => (li.Quantity ?? 0m) * (li.UnitPrice ?? 0m)));
        Assert.All(vm.LineItems, li => Assert.Equal("RNT-1", li.RentalRecordId));
        Assert.Equal(0m, vm.SecurityDeposit);
    }

    private void SeedOneItemRental(RentalStatus status, decimal? depositRefunded)
    {
        Company.Customers.Add(new Customer { Id = "CUST-1", Name = "Bob" });
        Company.Products.Add(new Product { Id = "P1", Name = "Ladder" });
        Company.Inventory.Add(new InventoryItem { Id = "INV-1", ProductId = "P1", InStock = 5 });
        Company.RentalInventory.Add(new RentalItem { Id = "RI-1", InventoryItemId = "INV-1" });
        Company.Rentals.Add(new RentalRecord
        {
            Id = "RNT-1", CustomerId = "CUST-1", Status = status,
            StartDate = DateTime.Today.AddDays(-2), DueDate = DateTime.Today,
            ReturnDate = status == RentalStatus.Returned ? DateTime.Today : null,
            SecurityDeposit = 100m, DepositRefunded = depositRefunded, TotalCost = 20m,
            LineItems = [new RentalLineItem { RentalItemId = "RI-1", Quantity = 1, RateType = RateType.Daily, RateAmount = 10m, SecurityDeposit = 100m }]
        });
    }

    [Fact]
    public void InvoiceFromAReturnedRental_BillsOnlyTheKeptDeposit_AsACharge()
    {
        SeedOneItemRental(RentalStatus.Returned, depositRefunded: 40m);

        var vm = new InvoiceModalsViewModel();
        vm.OpenCreateFromRental("RNT-1");

        Assert.Equal(new[] { 20m, 60m }, vm.LineItems.Select(li => (li.Quantity ?? 0m) * (li.UnitPrice ?? 0m)));
        Assert.Equal(0m, vm.SecurityDeposit);
    }

    [Fact]
    public void InvoiceFromARentalStillOut_BillsTheWholeDeposit()
    {
        SeedOneItemRental(RentalStatus.Active, depositRefunded: null);

        var vm = new InvoiceModalsViewModel();
        vm.OpenCreateFromRental("RNT-1");

        Assert.Equal(new[] { 20m }, vm.LineItems.Select(li => (li.Quantity ?? 0m) * (li.UnitPrice ?? 0m)));
        Assert.Equal(100m, vm.SecurityDeposit);
    }

    [Fact]
    public void InvoiceFromAnInvoicedRental_BillsOnlyWhatTheReturnAdded()
    {
        SeedOneItemRental(RentalStatus.Returned, depositRefunded: 100m);
        Company.Invoices.Add(new Invoice
        {
            Id = "INV-1", CustomerId = "CUST-1", SecurityDeposit = 100m,
            LineItems = [new() { RentalRecordId = "RNT-1", Quantity = 1, UnitPrice = 10m }]
        });
        Company.Rentals.Single().InvoiceIds.Add("INV-1");

        var vm = new InvoiceModalsViewModel();
        vm.OpenCreateFromRental("RNT-1");

        Assert.Equal(new[] { 10m }, vm.LineItems.Select(li => (li.Quantity ?? 0m) * (li.UnitPrice ?? 0m)));
        Assert.Equal(0m, vm.SecurityDeposit);
    }

    [Fact]
    public void CreateInvoice_IsOfferedAgainOnlyForChargesNotYetInvoiced()
    {
        var row = new RentalRecordDisplayItem { Status = nameof(RentalStatus.Returned), HasInvoices = true };
        Assert.False(row.CanGenerateInvoice);

        row = new RentalRecordDisplayItem { Status = nameof(RentalStatus.Returned), HasInvoices = true, Paid = true, HasUnbilledCharges = true };
        Assert.True(row.CanGenerateInvoice);
    }
}
