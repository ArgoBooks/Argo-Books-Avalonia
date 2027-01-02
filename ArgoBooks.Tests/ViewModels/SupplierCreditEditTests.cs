using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// A supplier credit, the refund recorded when a purchase is marked returned, carries a copy of the
/// purchase's line, so the expense form would rebuild it as the whole purchase. It is changed through its return.
/// </summary>
public class SupplierCreditEditTests : ModalViewModelTestBase
{
    private Expense Credit()
    {
        Company.Settings.Localization.Currency = "USD";
        var credit = new Expense
        {
            Id = "PUR-2", Date = new DateTime(2024, 3, 1), OriginalCurrency = "USD",
            Description = "Refund for PUR-1",
            Amount = -79.64m, TaxAmount = -10.35m, Total = -89.99m, TotalUSD = -89.99m,
            LineItems = [new() { Description = "Bundle", Quantity = 1, UnitPrice = 2437.46m }]
        };
        Company.Expenses.Add(credit);
        Company.Returns.Add(new Return
        {
            Id = "RET-1", ReturnType = "Expense", OriginalTransactionId = "PUR-1", RefundRecordId = "PUR-2",
            RefundAmount = 89.99m, Items = [new() { Quantity = 1 }]
        });
        return credit;
    }

    [Fact]
    public void EditingASupplierCredit_OpensNoForm()
    {
        var credit = Credit();
        var vm = new ExpenseModalsViewModel();

        vm.OpenEditModal(new ExpenseDisplayItem { Id = credit.Id });

        Assert.False(vm.IsAddEditModalOpen);
        Assert.Equal(-89.99m, credit.Total);
    }

    [Fact]
    public void ExpensesPage_ShowsTheReturnOnThePurchase_AndNoRowForTheCredit()
    {
        var credit = Credit();
        Company.Expenses.Add(new Expense
        {
            Id = "PUR-1", Date = new DateTime(2024, 2, 1), OriginalCurrency = "USD", Description = "Bundle",
            Amount = 79.64m, TaxAmount = 10.35m, Total = 89.99m, TotalUSD = 89.99m,
            LineItems = [new() { Description = "Bundle", Quantity = 1, UnitPrice = 79.64m }]
        });

        var page = new ExpensesPageViewModel();
        var row = page.Expenses.Single();

        Assert.Equal("PUR-1", row.Id);
        Assert.DoesNotContain(page.Expenses, e => e.Id == credit.Id);
        Assert.True(row.IsReturned);
        Assert.True(row.HasReturn);
        Assert.False(row.CanMarkAsReturned);
        Assert.False(row.CanMarkAsLostDamaged);
        page.Cleanup();
    }

    [Fact]
    public void ASupplierCredit_KeepsNegativePartsSummingToItsTax()
    {
        Company.Settings.Localization.Currency = "USD";
        var purchase = new Expense
        {
            Id = "PUR-1", Date = new DateTime(2026, 2, 1), OriginalCurrency = "USD", Description = "Paper",
            Quantity = 2, UnitPrice = 50m, Amount = 100m, TaxAmount = 14.98m, Total = 114.98m, TotalUSD = 114.98m,
            TaxCodeId = "CA:gst-qst", SupplyPlace = new() { Country = "CA", Region = "QC" },
            TaxParts =
            [
                new() { AgencyId = "ca-cra", PartId = "ca-gst", Name = "GST", Percent = 5m, Taxable = 100m, Amount = 5.00m, ClaimableShare = 1m },
                new() { AgencyId = "ca-rq", PartId = "ca-qst", Name = "QST", Percent = 9.975m, Taxable = 100m, Amount = 9.98m, ClaimableShare = 1m }
            ],
            LineItems = [new() { Description = "Paper", Quantity = 2, UnitPrice = 50m }]
        };
        Company.Expenses.Add(purchase);
        var returned = new Return
        {
            Id = "RET-1", ReturnType = "Expense", OriginalTransactionId = "PUR-1", ReturnDate = new DateTime(2026, 2, 10),
            RefundAmount = 57.49m, RefundTax = 7.49m, Items = [new() { LineIndex = 0, Quantity = 1 }]
        };
        Company.Returns.Add(returned);

        var credit = ArgoBooks.Core.Services.ReturnRefunds.Record(Company, returned)!.Expense!;

        Assert.Equal(-7.49m, credit.TaxAmount);
        Assert.Equal("CA:gst-qst", credit.TaxCodeId);
        Assert.Equal("QC", credit.SupplyPlace?.Region);
        Assert.Equal([-2.50m, -4.99m], credit.TaxParts.Select(p => p.Amount));
        Assert.Equal(credit.TaxAmount, credit.TaxParts.Sum(p => p.Amount));
        Assert.Equal([-50.00m, -50.00m], credit.TaxParts.Select(p => p.Taxable));
        Assert.NotSame(purchase.SupplyPlace, credit.SupplyPlace);
        Assert.Equal([5.00m, 9.98m], purchase.TaxParts.Select(p => p.Amount));
    }

    [Fact]
    public void BulkEditing_LeavesASupplierCreditAlone()
    {
        var credit = Credit();
        Company.Suppliers.Add(new() { Id = "S9", Name = "Other" });
        var vm = new ExpenseModalsViewModel();

        var result = vm.SetCounterparty([credit.Id], "S9");

        Assert.Equal(0, result.Changed);
        Assert.Null(credit.SupplierId);
    }
}
