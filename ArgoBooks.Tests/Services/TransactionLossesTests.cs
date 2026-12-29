using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// Marking part of a sale or purchase lost or damaged: the quantity and value each record keeps, what is
/// left to return or lose, and the tax and reports a loss leaves alone (docs/Calculations.md §10).
/// </summary>
public class TransactionLossesTests
{
    private static readonly DateTime Discovered = new(2024, 3, 20);

    // Five chairs at 50 and two boxes of paper at 10, plus 13% tax and 20 shipping.
    private static Expense Purchase() => new()
    {
        Id = "PUR-1", Date = new DateTime(2024, 3, 5), OriginalCurrency = "USD",
        Amount = 270m, TaxAmount = 35.10m, ShippingCost = 20m, Total = 325.10m, TotalUSD = 325.10m,
        LineItems =
        [
            new LineItem { Description = "Chair", ProductId = "PRD-1", Quantity = 5, UnitPrice = 50m },
            new LineItem { Description = "Paper", ProductId = "PRD-2", Quantity = 2, UnitPrice = 10m }
        ]
    };

    // Five chairs sold at 100 with 13 tax each.
    private static Revenue Sale() => new()
    {
        Id = "REV-1", Date = new DateTime(2024, 2, 10), OriginalCurrency = "USD",
        Amount = 500m, TaxAmount = 65m, Total = 565m, TotalUSD = 565m, PaymentStatus = RevenuePaymentStatus.Paid,
        LineItems = [new LineItem { Description = "Chair", ProductId = "PRD-1", Quantity = 5, UnitPrice = 100m }]
    };

    private static CompanyData Books()
    {
        var data = new CompanyData();
        data.Expenses.Add(Purchase());
        data.Revenues.Add(Sale());
        return data;
    }

    private static List<LostDamaged> Lose(CompanyData data, Transaction transaction, Dictionary<int, decimal> quantities) =>
        TransactionLosses.Record(data, transaction, quantities, LostDamagedReason.Damaged, "", Discovered);

    [Fact]
    public void MarkingOneChairOfFive_RecordsThatLine_AtItsShareBeforeTax()
    {
        var data = Books();
        var purchase = data.Expenses[0];

        var loss = Assert.Single(Lose(data, purchase, new() { [0] = 1 }));

        Assert.Equal(("PUR-1", "PRD-1", 0, 1m), (loss.InventoryItemId, loss.ProductId, loss.LineIndex, loss.Quantity));
        Assert.Equal(50m, loss.ValueLost);
        Assert.Same(loss, Assert.Single(data.LostDamaged));
    }

    [Fact]
    public void EachLineChosen_GetsARecordOfItsOwn()
    {
        var data = Books();

        var losses = Lose(data, data.Expenses[0], new() { [0] = 2, [1] = 1 });

        Assert.Equal([("PRD-1", 2m, 100m), ("PRD-2", 1m, 10m)], losses.Select(l => (l.ProductId, l.Quantity, l.ValueLost)));
        Assert.Equal(2, losses.Select(l => l.Id).Distinct().Count());
    }

    [Fact]
    public void ALineWhosePricesHoldTheTax_IsValuedWithoutIt()
    {
        var data = new CompanyData();
        var purchase = new Expense
        {
            Id = "PUR-1", Date = new DateTime(2024, 3, 5), OriginalCurrency = "USD", PricesIncludeTax = true,
            Amount = 226m, TaxAmount = 26m, Total = 226m, TotalUSD = 226m,
            LineItems = [new LineItem { Description = "Chair", Quantity = 2, UnitPrice = 113m }]
        };
        data.Expenses.Add(purchase);

        Assert.Equal(100m, Assert.Single(Lose(data, purchase, new() { [0] = 1 })).ValueLost);
    }

    [Fact]
    public void WhatIsLostOrReturned_IsNeverLostOrReturnedAgain()
    {
        var data = Books();
        var purchase = data.Expenses[0];
        Lose(data, purchase, new() { [0] = 2 });

        var line = TransactionReturns.LinesOf(data, purchase)[0];
        Assert.Equal((2m, 3m), (line.AlreadyLost, line.Left));

        var change = TransactionReturns.Record(data, purchase,
            new TransactionReturns.Request(new Dictionary<int, decimal> { [0] = 5 }, false, false, 0m, false, "Defective", "", Discovered));
        Assert.Equal(3m, Assert.Single(change.Record.Items).Quantity);

        Assert.Empty(Lose(data, purchase, new() { [0] = 1 }));
        Assert.False(TransactionReturns.LinesOf(data, purchase)[0].Left > 0);
        Assert.True(TransactionReturns.HasLeft(data, purchase));
    }

    [Fact]
    public void ALossOfPartOfALine_LeavesTheRestToReturn_AndTheReturnTakesNoMore()
    {
        var data = Books();
        var sale = data.Revenues[0];
        Lose(data, sale, new() { [0] = 1 });

        var change = TransactionReturns.Record(data, sale,
            new TransactionReturns.Request(new Dictionary<int, decimal> { [0] = 5 }, false, false, 0m, false, "Defective", "", Discovered));

        Assert.Equal(4m, Assert.Single(change.Record.Items).Quantity);
        Assert.Equal(452m, change.Record.RefundAmount);
        Assert.False(TransactionReturns.HasLeft(data, sale));
        Assert.False(TransactionReturns.ReturnedState(data, sale).All);
    }

    [Fact]
    public void ALossThatNamesNoLine_CountsAsAllOfIt()
    {
        var data = Books();
        var purchase = data.Expenses[0];
        data.LostDamaged.Add(new LostDamaged { Id = "LOST-001", InventoryItemId = purchase.Id, Quantity = 7 });

        Assert.All(TransactionReturns.LinesOf(data, purchase), l => Assert.Equal(0m, l.Left));
        Assert.False(TransactionReturns.HasLeft(data, purchase));
    }

    // A company with no registrations follows no country's rules, so the claim is kept, and the sale's tax is still owed.
    [Fact]
    public void LosingPartOfASaleAndAPurchase_ChangesNoTax()
    {
        var data = Books();
        var quarter = SalesTaxPeriods.Containing(new DateTime(2024, 3, 1), SalesTaxFrequency.Quarterly);
        var before = SalesTaxPeriods.For(data, quarter, (usd, _) => usd);

        Lose(data, data.Expenses[0], new() { [0] = 1 });
        Lose(data, data.Revenues[0], new() { [0] = 1 });
        var after = SalesTaxPeriods.For(data, quarter, (usd, _) => usd);

        Assert.Equal((65m, 35.10m), (before.Collected, before.ClaimedBack));
        Assert.Equal(before, after);
    }

    // An imported or scanned purchase never put its goods in stock, so losing them takes none out.
    [Fact]
    public void ALossOnAPurchaseThatMovedNoStock_MovesNone()
    {
        var data = Books();
        data.Products.Add(new Product { Id = "PRD-1", Name = "Chair", TrackInventory = true });
        data.Inventory.Add(new InventoryItem { Id = "INV-ITM-001", ProductId = "PRD-1", LocationId = "LOC-1", InStock = 5m, UnitCost = 50m });

        Lose(data, data.Expenses[0], new() { [0] = 1 });

        Assert.Equal(5m, data.Inventory[0].InStock);
        Assert.Empty(data.StockAdjustments);
    }

    [Fact]
    public void TheLossesReport_ShowsThePartLostAndItsValue()
    {
        var data = Books();
        Lose(data, data.Expenses[0], new() { [0] = 1 });

        var row = Assert.Single(new ReportTableDataService(data, new ReportFilters
        {
            StartDate = new DateTime(2024, 1, 1),
            EndDate = new DateTime(2024, 12, 31)
        }).GetLossesTableData(new TableReportElement { MaxRows = 10 }));

        Assert.Equal((1m, 50m), (row.Quantity, row.EstimatedValue));
    }
}
