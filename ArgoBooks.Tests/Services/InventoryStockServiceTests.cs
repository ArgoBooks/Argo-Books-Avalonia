using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// Stock and cost of goods sold for purchases, sales, edits and transfers (docs/Calculations.md §14).
/// </summary>
public class InventoryStockServiceTests
{
    private static readonly Location Shop = new() { Id = "LOC-1", Name = "Shop" };
    private static readonly Location Warehouse = new() { Id = "LOC-2", Name = "Warehouse" };

    private static CompanyData Company(params Location[] locations)
    {
        var data = new CompanyData();
        data.Locations.AddRange(locations);
        data.Products.Add(new Product { Id = "PRD-1", Name = "Flour", Sku = "FLR", TrackInventory = true, CostPrice = 2m });
        data.Products.Add(new Product { Id = "PRD-2", Name = "Delivery", Sku = "DLV" });
        return data;
    }

    private static InventoryItem Stock(CompanyData data, decimal inStock, decimal unitCost, decimal openingUnits = 0, string locationId = "LOC-1")
    {
        var item = new InventoryItem
        {
            Id = "INV-" + locationId,
            ProductId = "PRD-1",
            LocationId = locationId,
            InStock = inStock,
            UnitCost = unitCost,
            OpeningUnits = openingUnits
        };
        data.Inventory.Add(item);
        return item;
    }

    private static LineItem Line(string productId, decimal quantity, decimal unitPrice, string? locationId = null) =>
        new() { ProductId = productId, Quantity = quantity, UnitPrice = unitPrice, LocationId = locationId };

    private static Expense Purchase(params LineItem[] lines)
    {
        var total = lines.Sum(l => l.Subtotal);
        return new Expense { Id = "PUR-1", Date = new DateTime(2026, 1, 5), OriginalCurrency = "USD", Total = total, Amount = total, LineItems = [.. lines] };
    }

    private static Revenue Sale(params LineItem[] lines)
    {
        var total = lines.Sum(l => l.Subtotal);
        return new Revenue
        {
            Id = "REV-1", Date = new DateTime(2026, 1, 10), OriginalCurrency = "USD", Total = total, Amount = total,
            PaymentStatus = RevenuePaymentStatus.Paid, LineItems = [.. lines]
        };
    }

    [Fact]
    public void Purchase_AddsStock_MarksTheLineAsStock_AndSetsCost()
    {
        var data = Company(Shop);
        var purchase = Purchase(Line("PRD-1", 10, 3m));

        InventoryStockService.Apply(data, purchase.LineItems, purchase, isPurchase: true);

        var item = Assert.Single(data.Inventory);
        Assert.Equal(10m, item.InStock);
        Assert.Equal("LOC-1", item.LocationId);
        Assert.Equal(3m, item.UnitCost);
        Assert.True(purchase.LineItems[0].IsStockPurchase);
        Assert.Equal(3m, data.GetProduct("PRD-1")!.CostPrice);
    }

    [Fact]
    public void DiscountedPurchase_CostsTheStockAfterItsShareOfTheDiscount()
    {
        var data = Company(Shop);
        var purchase = Purchase(Line("PRD-1", 10, 10m), Line("PRD-2", 1, 100m));
        purchase.Discount = 40m;

        InventoryStockService.Apply(data, purchase.LineItems, purchase, isPurchase: true);

        Assert.Equal(8m, Assert.Single(data.Inventory).UnitCost);
        Assert.Equal(8m, data.GetProduct("PRD-1")!.CostPrice);
        Assert.True(purchase.StockCostAfterDiscount);
    }

    [Fact]
    public void DeletingTheLatestPurchase_RestoresAnOlderDiscountedPurchaseAtTheFullPriceItWasCostedAt()
    {
        var data = Company(Shop);
        var older = Purchase(Line("PRD-1", 10, 10m));
        older.Discount = 20m;
        InventoryStockService.Apply(data, older.LineItems, older, isPurchase: true);
        older.StockCostAfterDiscount = false;
        data.Expenses.Add(older);
        var latest = Purchase(Line("PRD-1", 5, 6m));
        latest.Id = "PUR-2";
        latest.Date = new DateTime(2026, 2, 5);
        InventoryStockService.Apply(data, latest.LineItems, latest, isPurchase: true);
        data.Expenses.Add(latest);

        InventoryStockService.ApplyEdit(data, latest.LineItems, [], latest, isPurchase: true, "Expense deleted");

        Assert.Equal(10m, Assert.Single(data.Inventory).UnitCost);
        Assert.Equal(10m, data.GetProduct("PRD-1")!.CostPrice);
    }

    [Fact]
    public void BillForAPurchaseOrder_CostsTheOrderedStockWhileOnlyReceivingAddsIt()
    {
        var data = Company(Shop);
        data.Products.Add(new Product { Id = "PRD-3", Name = "Sugar", Sku = "SGR", TrackInventory = true });
        var item = Stock(data, inStock: 0, unitCost: 8m);
        var order = new PurchaseOrder
        {
            Id = "PO-1", PoNumber = "#PO-1", OrderDate = new DateTime(2026, 1, 1), OriginalCurrency = "USD",
            LineItems = [new PurchaseOrderLineItem { ProductId = "PRD-1", Quantity = 10, UnitCost = 10m }]
        };
        data.PurchaseOrders.Add(order);
        InventoryStockService.ReceivePurchaseOrder(data, order, [(order.LineItems[0], 4m)]);
        order.LineItems[0].QuantityReceived = 4;

        var bill = Purchase(Line("PRD-1", 10, 10m), Line("PRD-3", 2, 5m));
        bill.PurchaseOrderId = order.Id;
        InventoryStockService.Apply(data, bill.LineItems, bill, isPurchase: true);
        data.Expenses.Add(bill);

        Assert.Equal((4m, 10m), (item.InStock, item.UnitCost));
        Assert.Equal(2m, data.Inventory.Single(i => i.ProductId == "PRD-3").InStock);

        InventoryStockService.ReceivePurchaseOrder(data, order, [(order.LineItems[0], 6m)]);
        Assert.Equal(10m, item.InStock);

        InventoryStockService.ApplyEdit(data, bill.LineItems, [], bill, isPurchase: true, "Expense deleted");
        Assert.Equal(10m, item.InStock);
        Assert.Equal(0m, data.Inventory.Single(i => i.ProductId == "PRD-3").InStock);
    }

    [Fact]
    public void Sale_RecordsCostOfGoodsSoldAtTheStockUnitCost()
    {
        var data = Company(Shop);
        var item = Stock(data, inStock: 10, unitCost: 3m);
        var sale = Sale(Line("PRD-1", 4, 10m));

        InventoryStockService.Apply(data, sale.LineItems, sale, isPurchase: false);

        Assert.Equal(6m, item.InStock);
        Assert.Equal(12m, sale.LineItems[0].CostOfGoodsUSD);
    }

    [Fact]
    public void Sale_UsesOpeningUnitsFirst_AtNoCost()
    {
        var data = Company(Shop);
        var item = Stock(data, inStock: 10, unitCost: 2m, openingUnits: 3);
        var sale = Sale(Line("PRD-1", 5, 10m));

        InventoryStockService.Apply(data, sale.LineItems, sale, isPurchase: false);

        Assert.Equal(3m, sale.LineItems[0].OpeningUnitsUsed);
        Assert.Equal(4m, sale.LineItems[0].CostOfGoodsUSD);
        Assert.Equal(0m, item.OpeningUnits);
    }

    [Fact]
    public void UntrackedProduct_MovesNoStock_AndCarriesNoCost()
    {
        var data = Company(Shop);
        var sale = Sale(Line("PRD-2", 1, 25m));

        var changes = InventoryStockService.Apply(data, sale.LineItems, sale, isPurchase: false);

        Assert.Empty(changes);
        Assert.Empty(data.Inventory);
        Assert.Null(sale.LineItems[0].CostOfGoodsUSD);
    }

    [Fact]
    public void DecimalQuantities_MoveExactly()
    {
        var data = Company(Shop);
        var purchase = Purchase(Line("PRD-1", 2.5m, 4m));
        InventoryStockService.Apply(data, purchase.LineItems, purchase, isPurchase: true);

        var sale = Sale(Line("PRD-1", 0.75m, 10m));
        InventoryStockService.Apply(data, sale.LineItems, sale, isPurchase: false);

        var item = Assert.Single(data.Inventory);
        Assert.Equal(1.75m, item.InStock);
        Assert.Equal(3m, sale.LineItems[0].CostOfGoodsUSD);
    }

    [Fact]
    public void Edit_RecordsOneAdjustmentForTheNetChange()
    {
        var data = Company(Shop);
        var item = Stock(data, inStock: 10, unitCost: 2m);
        var sale = Sale(Line("PRD-1", 4, 10m));
        InventoryStockService.Apply(data, sale.LineItems, sale, isPurchase: false);

        var edited = new List<LineItem> { Line("PRD-1", 1, 10m) };
        InventoryStockService.ApplyEdit(data, sale.LineItems, edited, sale, isPurchase: false, "Revenue edited");

        Assert.Equal(9m, item.InStock);
        Assert.Equal(2, data.StockAdjustments.Count);
        Assert.Equal(AdjustmentType.Add, data.StockAdjustments[1].AdjustmentType);
        Assert.Equal(3m, data.StockAdjustments[1].Quantity);
        Assert.Equal(2m, edited[0].CostOfGoodsUSD);
    }

    // A later purchase at a new price must not re-price a sale that is only being edited.
    [Fact]
    public void Edit_KeepsTheSalesUnitCost_WhenTheStockCostChangedSince()
    {
        var data = Company(Shop);
        var item = Stock(data, inStock: 10, unitCost: 2m);
        var sale = Sale(Line("PRD-1", 4, 10m));
        InventoryStockService.Apply(data, sale.LineItems, sale, isPurchase: false);
        item.UnitCost = 5m;

        var edited = new List<LineItem> { Line("PRD-1", 5, 10m) };
        InventoryStockService.ApplyEdit(data, sale.LineItems, edited, sale, isPurchase: false, "Revenue edited");

        Assert.Equal(10m, edited[0].CostOfGoodsUSD);
    }

    [Fact]
    public void Delete_GivesBackStockAndTheOpeningUnitsItUsed()
    {
        var data = Company(Shop);
        var item = Stock(data, inStock: 10, unitCost: 2m, openingUnits: 5);
        var sale = Sale(Line("PRD-1", 4, 10m));
        InventoryStockService.Apply(data, sale.LineItems, sale, isPurchase: false);
        Assert.Equal(1m, item.OpeningUnits);

        InventoryStockService.ApplyEdit(data, sale.LineItems, [], sale, isPurchase: false, "Revenue deleted");

        Assert.Equal(10m, item.InStock);
        Assert.Equal(5m, item.OpeningUnits);
    }

    // What a transaction saved by an older version recorded when it moved stock.
    private static void Moved(CompanyData data, InventoryItem item, string transactionId, AdjustmentType type, decimal quantity) =>
        data.StockAdjustments.Add(new StockAdjustment
        {
            Id = "ADJ-OLD-" + transactionId, InventoryItemId = item.Id, AdjustmentType = type, Quantity = quantity,
            ReferenceNumber = transactionId, IsAutoGenerated = true
        });

    [Fact]
    public void Edit_OfASaleFromBeforeCostOfGoods_MovesStockButRecordsNoCost()
    {
        var data = Company(Shop);
        var item = Stock(data, inStock: 6, unitCost: 2m, openingUnits: 6);
        var oldSale = Sale(Line("PRD-1", 4, 10m));
        Moved(data, item, oldSale.Id, AdjustmentType.Remove, 4);

        var edited = new List<LineItem> { Line("PRD-1", 3, 10m) };
        InventoryStockService.ApplyEdit(data, oldSale.LineItems, edited, oldSale, isPurchase: false, "Revenue edited");

        Assert.Equal(7m, item.InStock);
        Assert.Null(edited[0].CostOfGoodsUSD);
        Assert.Equal(6m, item.OpeningUnits);
    }

    [Fact]
    public void Edit_OfAPurchaseFromBeforeCostOfGoods_StaysAnExpense()
    {
        var data = Company(Shop);
        var item = Stock(data, inStock: 10, unitCost: 2m, openingUnits: 10);
        var oldPurchase = Purchase(Line("PRD-1", 10, 2m));
        Moved(data, item, oldPurchase.Id, AdjustmentType.Add, 10);

        var edited = new List<LineItem> { Line("PRD-1", 8, 5m) };
        InventoryStockService.ApplyEdit(data, oldPurchase.LineItems, edited, oldPurchase, isPurchase: true, "Expense edited");

        Assert.Equal(8m, item.InStock);
        Assert.False(edited[0].IsStockPurchase);
        Assert.Equal(2m, item.UnitCost);
    }

    // Saved while the product did not track stock, or brought in from a bank statement, so the purchase added none and stays an expense when edited.
    [Fact]
    public void Edit_OfAPurchaseThatNeverMovedStock_LeavesStockAndCostAlone()
    {
        var data = Company(Shop);
        var item = Stock(data, inStock: 0, unitCost: 2m);
        var purchase = Purchase(Line("PRD-1", 1, 500m));
        var edited = new List<LineItem> { Line("PRD-1", 1, 500m) };

        var changes = InventoryStockService.ApplyEdit(data, purchase.LineItems, edited, purchase, isPurchase: true, "Expense edited");

        Assert.Empty(changes);
        Assert.Equal(0m, item.InStock);
        Assert.Equal(2m, item.UnitCost);
        Assert.False(edited[0].IsStockPurchase);
    }

    [Fact]
    public void Edit_AddingATrackedProductToASaleWithNone_MovesItsStock()
    {
        var data = Company(Shop);
        var item = Stock(data, inStock: 5, unitCost: 2m);
        var sale = Sale(Line("PRD-2", 1, 20m));

        InventoryStockService.ApplyEdit(data, sale.LineItems, [Line("PRD-2", 1, 20m), Line("PRD-1", 2, 10m)], sale, isPurchase: false, "Revenue edited");

        Assert.Equal(3m, item.InStock);
    }

    [Fact]
    public void Delete_OfASaleThatNeverMovedStock_LeavesStockAlone()
    {
        var data = Company(Shop);
        var item = Stock(data, inStock: 5, unitCost: 2m);
        var sale = Sale(Line("PRD-1", 2, 10m));

        InventoryStockService.ApplyEdit(data, sale.LineItems, [], sale, isPurchase: false, "Revenue deleted");

        Assert.Equal(5m, item.InStock);
    }

    [Fact]
    public void Revert_PutsEverythingBack_AndRemovesAStockRecordItCreated()
    {
        var data = Company(Shop);
        var purchase = Purchase(Line("PRD-1", 10, 3m));
        var changes = InventoryStockService.Apply(data, purchase.LineItems, purchase, isPurchase: true);

        InventoryStockService.Revert(data, changes);

        Assert.Empty(data.Inventory);
        Assert.Empty(data.StockAdjustments);
        Assert.Equal(2m, data.GetProduct("PRD-1")!.CostPrice);
    }

    [Fact]
    public void Sale_TakesFromTheLineLocation_WhenStockedAtSeveral()
    {
        var data = Company(Shop, Warehouse);
        var shop = Stock(data, inStock: 5, unitCost: 2m, locationId: "LOC-1");
        var warehouse = Stock(data, inStock: 5, unitCost: 2m, locationId: "LOC-2");
        var sale = Sale(Line("PRD-1", 2, 10m, locationId: "LOC-2"));

        InventoryStockService.Apply(data, sale.LineItems, sale, isPurchase: false);

        Assert.Equal(5m, shop.InStock);
        Assert.Equal(3m, warehouse.InStock);
    }

    [Fact]
    public void Purchase_WithNoStockRecord_GoesToTheFirstLocation_OrANewOne()
    {
        var withLocations = Company(Warehouse, Shop);
        var purchase = Purchase(Line("PRD-1", 1, 3m));
        InventoryStockService.Apply(withLocations, purchase.LineItems, purchase, isPurchase: true);
        Assert.Equal("LOC-2", Assert.Single(withLocations.Inventory).LocationId);
        Assert.Equal("LOC-2", purchase.LineItems[0].LocationId);

        var withoutLocations = Company();
        var another = Purchase(Line("PRD-1", 1, 3m));
        InventoryStockService.Apply(withoutLocations, another.LineItems, another, isPurchase: true);
        // A company with no locations gets a real one, not a placeholder that shows as "Default"
        // in the pickers and cannot be renamed or deleted.
        var created = Assert.Single(withoutLocations.Locations);
        Assert.Equal("Main", created.Name);
        Assert.Equal(created.Id, Assert.Single(withoutLocations.Inventory).LocationId);
    }

    [Fact]
    public void ForeignCurrencyPurchase_SetsUnitCostInUsd_AndLeavesCostPriceAlone()
    {
        var data = Company(Shop);
        var purchase = Purchase(Line("PRD-1", 10, 10m));
        purchase.OriginalCurrency = "CAD";
        purchase.TotalUSD = 75m;

        InventoryStockService.Apply(data, purchase.LineItems, purchase, isPurchase: true);

        Assert.Equal(7.5m, Assert.Single(data.Inventory).UnitCost);
        Assert.Equal(2m, data.GetProduct("PRD-1")!.CostPrice);
    }

    [Fact]
    public void Transfer_MovesStockAndOpeningUnitsInProportion_AndRevertUndoesIt()
    {
        var data = Company(Shop, Warehouse);
        var source = Stock(data, inStock: 10, unitCost: 3m, openingUnits: 4, locationId: "LOC-1");

        var result = InventoryStockService.Transfer(data, source, "LOC-2", 5m, "Restock the warehouse");

        Assert.Equal(5m, source.InStock);
        Assert.Equal(2m, source.OpeningUnits);
        Assert.True(result.DestinationCreated);
        Assert.Equal(5m, result.Destination.InStock);
        Assert.Equal(2m, result.Destination.OpeningUnits);
        Assert.Equal(3m, result.Destination.UnitCost);
        Assert.Single(data.StockTransfers);
        Assert.Equal(2, data.StockAdjustments.Count);

        InventoryStockService.RevertTransfer(data, result);

        Assert.Equal(10m, source.InStock);
        Assert.Equal(4m, source.OpeningUnits);
        Assert.Single(data.Inventory);
        Assert.Empty(data.StockTransfers);
        Assert.Empty(data.StockAdjustments);
    }

    [Fact]
    public void Transfer_IntoExistingStock_AveragesTheCostByCostedUnits_AndRevertPutsItBack()
    {
        var data = Company(Shop, Warehouse);
        var source = Stock(data, inStock: 10, unitCost: 6m, locationId: "LOC-1");
        var destination = Stock(data, inStock: 6, unitCost: 2m, openingUnits: 2, locationId: "LOC-2");

        var result = InventoryStockService.Transfer(data, source, "LOC-2", 4m, "");

        // 4 costed units at 2 and 4 moved at 6.
        Assert.Equal(4m, destination.UnitCost);

        InventoryStockService.RevertTransfer(data, result);

        Assert.Equal(2m, destination.UnitCost);
        Assert.Equal(6m, destination.InStock);
    }

    [Fact]
    public void RevertTransfer_IntoStockWaitingForItsRate_KeepsTheCostFilledInSince()
    {
        var data = Company(Shop, Warehouse);
        var source = Stock(data, inStock: 10, unitCost: 6m, locationId: "LOC-1");
        var destination = Stock(data, inStock: 3, unitCost: 0m, locationId: "LOC-2");
        destination.IsPendingConversion = true;

        var result = InventoryStockService.Transfer(data, source, "LOC-2", 4m, "");
        destination.UnitCost = 5m;
        destination.IsPendingConversion = false;

        InventoryStockService.RevertTransfer(data, result);

        Assert.Equal(5m, destination.UnitCost);
        Assert.Equal(3m, destination.InStock);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void Transfer_IntoStockAtOrBelowZero_TakesTheSourceCost(decimal destinationStock)
    {
        var data = Company(Shop, Warehouse);
        var source = Stock(data, inStock: 10, unitCost: 6m, locationId: "LOC-1");
        var destination = Stock(data, inStock: destinationStock, unitCost: 2m, locationId: "LOC-2");

        InventoryStockService.Transfer(data, source, "LOC-2", 5m, "");

        Assert.Equal(6m, destination.UnitCost);
    }

    // Revenue made from an invoice moves no stock, so correcting its description must not either.
    [Fact]
    public void Edit_OfRevenueCreatedFromAnInvoice_LeavesStockAlone()
    {
        var data = Company(Shop);
        var item = Stock(data, inStock: 20, unitCost: 2m);
        var sale = Sale(Line("PRD-1", 5, 10m));
        sale.InvoiceId = "INV-1";
        var edited = new List<LineItem> { Line("PRD-1", 5, 10m) };

        InventoryStockService.ApplyEdit(data, sale.LineItems, edited, sale, isPurchase: false, "Revenue edited");

        Assert.Equal(20m, item.InStock);
        Assert.Null(edited[0].CostOfGoodsUSD);
    }

    // Stock is costed at its last purchase. Fixing a note on the January purchase must not put
    // its price back over the one from March.
    [Fact]
    public void Edit_OfAnEarlierPurchase_KeepsTheCostALaterPurchaseSet()
    {
        var data = Company(Shop);
        var january = Purchase(Line("PRD-1", 10, 5m));
        InventoryStockService.Apply(data, january.LineItems, january, isPurchase: true);
        data.Expenses.Add(january);
        var march = new Expense
        {
            Id = "PUR-2", Date = new DateTime(2026, 3, 5), OriginalCurrency = "USD", Total = 80m, Amount = 80m,
            LineItems = [Line("PRD-1", 10, 8m)]
        };
        InventoryStockService.Apply(data, march.LineItems, march, isPurchase: true);
        data.Expenses.Add(march);
        var item = data.Inventory.Single();
        Assert.Equal(8m, item.UnitCost);

        InventoryStockService.ApplyEdit(data, january.LineItems, [Line("PRD-1", 10, 5m)], january, isPurchase: true, "Expense edited");

        Assert.Equal(8m, item.UnitCost);
        Assert.Equal(20m, item.InStock);
    }

    [Fact]
    public void Delete_OfTheLatestPurchase_PutsBackTheCostOfThePurchaseBefore()
    {
        var data = Company(Shop);
        var january = Purchase(Line("PRD-1", 10, 5m));
        InventoryStockService.Apply(data, january.LineItems, january, isPurchase: true);
        data.Expenses.Add(january);
        var march = new Expense
        {
            Id = "PUR-2", Date = new DateTime(2026, 3, 5), OriginalCurrency = "USD", Total = 80m, Amount = 80m,
            LineItems = [Line("PRD-1", 10, 8m)]
        };
        InventoryStockService.Apply(data, march.LineItems, march, isPurchase: true);
        data.Expenses.Add(march);
        var item = data.Inventory.Single();

        var changes = InventoryStockService.ApplyEdit(data, march.LineItems, [], march, isPurchase: true, "Expense deleted");

        Assert.Equal(5m, item.UnitCost);
        Assert.Equal(10m, item.InStock);

        InventoryStockService.Revert(data, changes);

        Assert.Equal(8m, item.UnitCost);
        Assert.Equal(20m, item.InStock);
    }

    [Fact]
    public void Delete_OfTheLatestPurchase_PutsBackTheProductsCostPrice()
    {
        var data = Company(Shop);
        var january = Purchase(Line("PRD-1", 10, 5m));
        InventoryStockService.Apply(data, january.LineItems, january, isPurchase: true);
        data.Expenses.Add(january);
        var march = new Expense
        {
            Id = "PUR-2", Date = new DateTime(2026, 3, 5), OriginalCurrency = "USD", Total = 80m, Amount = 80m,
            LineItems = [Line("PRD-1", 10, 8m)]
        };
        InventoryStockService.Apply(data, march.LineItems, march, isPurchase: true);
        data.Expenses.Add(march);
        var product = data.GetProduct("PRD-1")!;

        var changes = InventoryStockService.ApplyEdit(data, march.LineItems, [], march, isPurchase: true, "Expense deleted");

        Assert.Equal(5m, product.CostPrice);

        InventoryStockService.Revert(data, changes);

        Assert.Equal(8m, product.CostPrice);
    }

    private static Expense SavePurchase(CompanyData data, string id, int month, decimal unitPrice, string locationId)
    {
        var purchase = new Expense
        {
            Id = id, Date = new DateTime(2026, month, 5), OriginalCurrency = "USD", Total = 10 * unitPrice, Amount = 10 * unitPrice,
            LineItems = [Line("PRD-1", 10, unitPrice, locationId)]
        };
        InventoryStockService.Apply(data, purchase.LineItems, purchase, isPurchase: true);
        data.Expenses.Add(purchase);
        return purchase;
    }

    [Fact]
    public void Delete_OfAPurchase_PutsBackTheCostPriceOfTheProductsLatestPurchaseAtAnyLocation()
    {
        var data = Company(Shop, Warehouse);
        Stock(data, inStock: 0, unitCost: 2m, locationId: "LOC-1");
        Stock(data, inStock: 0, unitCost: 2m, locationId: "LOC-2");
        SavePurchase(data, "PUR-1", 1, 10m, "LOC-1");
        var february = SavePurchase(data, "PUR-2", 2, 11m, "LOC-1");
        SavePurchase(data, "PUR-3", 3, 12m, "LOC-2");

        InventoryStockService.ApplyEdit(data, february.LineItems, [], february, isPurchase: true, "Expense deleted");

        Assert.Equal(10m, data.Inventory.Single(i => i.LocationId == "LOC-1").UnitCost);
        Assert.Equal(12m, data.GetProduct("PRD-1")!.CostPrice);
    }

    [Fact]
    public void Edit_OfAnEarlierPurchase_KeepsTheCostPriceALaterPurchaseAtAnotherLocationSet()
    {
        var data = Company(Shop, Warehouse);
        Stock(data, inStock: 0, unitCost: 2m, locationId: "LOC-1");
        Stock(data, inStock: 0, unitCost: 2m, locationId: "LOC-2");
        var january = SavePurchase(data, "PUR-1", 1, 10m, "LOC-1");
        SavePurchase(data, "PUR-3", 3, 12m, "LOC-2");
        var edited = january.LineItems.Select(l => l.Clone()).ToList();

        InventoryStockService.ApplyEdit(data, january.LineItems, edited, january, isPurchase: true, "Expense edited");

        Assert.Equal(12m, data.GetProduct("PRD-1")!.CostPrice);
    }

    [Fact]
    public void MovingTheLatestPurchaseBeforeAnother_PutsBackTheOthersCost()
    {
        var data = Company(Shop);
        var january = Purchase(Line("PRD-1", 10, 5m));
        january.Date = new DateTime(2026, 1, 10);
        InventoryStockService.Apply(data, january.LineItems, january, isPurchase: true);
        data.Expenses.Add(january);
        var march = new Expense
        {
            Id = "PUR-2", Date = new DateTime(2026, 3, 1), OriginalCurrency = "USD", Total = 80m, Amount = 80m,
            LineItems = [Line("PRD-1", 10, 8m)]
        };
        InventoryStockService.Apply(data, march.LineItems, march, isPurchase: true);
        data.Expenses.Add(march);
        var item = data.Inventory.Single();
        var oldLines = march.LineItems.Select(l => l.Clone()).ToList();

        march.Date = new DateTime(2026, 1, 1);
        var newLines = march.LineItems.Select(l => l.Clone()).ToList();
        var changes = InventoryStockService.ApplyEdit(data, oldLines, newLines, march, isPurchase: true, "Expense edited",
            previousDate: new DateTime(2026, 3, 1));

        Assert.Equal(5m, item.UnitCost);
        Assert.Equal(5m, data.GetProduct("PRD-1")!.CostPrice);
        Assert.Equal(20m, item.InStock);

        InventoryStockService.Revert(data, changes);

        Assert.Equal(8m, item.UnitCost);
        Assert.Equal(8m, data.GetProduct("PRD-1")!.CostPrice);
    }

    [Fact]
    public void Delete_OfAnEarlierPurchase_KeepsTheCostALaterPurchaseSet()
    {
        var data = Company(Shop);
        var january = Purchase(Line("PRD-1", 10, 5m));
        InventoryStockService.Apply(data, january.LineItems, january, isPurchase: true);
        data.Expenses.Add(january);
        var march = new Expense
        {
            Id = "PUR-2", Date = new DateTime(2026, 3, 5), OriginalCurrency = "USD", Total = 80m, Amount = 80m,
            LineItems = [Line("PRD-1", 10, 8m)]
        };
        InventoryStockService.Apply(data, march.LineItems, march, isPurchase: true);
        data.Expenses.Add(march);

        InventoryStockService.ApplyEdit(data, january.LineItems, [], january, isPurchase: true, "Expense deleted");

        Assert.Equal(8m, data.Inventory.Single().UnitCost);
    }

    // A supplier credit copies the returned purchase's lines, but it sends goods back rather than buying them.
    private static void ReturnPartOf(CompanyData data, Expense purchase, DateTime date) =>
        TransactionReturns.Record(data, purchase, new TransactionReturns.Request(
            new Dictionary<int, decimal> { [0] = 2 }, false, false, 0m, true, "Defective", "", date));

    [Fact]
    public void BackdatedPurchase_SetsTheCost_WhenOnlyASupplierCreditCameAfterIt()
    {
        var data = Company(Shop);
        var january = Purchase(Line("PRD-1", 10, 5m));
        InventoryStockService.Apply(data, january.LineItems, january, isPurchase: true);
        data.Expenses.Add(january);
        ReturnPartOf(data, january, new DateTime(2026, 4, 1));

        var march = new Expense
        {
            Id = "PUR-2", Date = new DateTime(2026, 3, 5), OriginalCurrency = "USD", Total = 80m, Amount = 80m,
            LineItems = [Line("PRD-1", 10, 8m)]
        };
        InventoryStockService.Apply(data, march.LineItems, march, isPurchase: true);
        data.Expenses.Add(march);

        Assert.Equal(8m, data.Inventory.Single().UnitCost);
    }

    [Fact]
    public void Delete_OfTheLatestPurchase_PutsBackTheEarlierCost_PastALaterSupplierCredit()
    {
        var data = Company(Shop);
        var january = Purchase(Line("PRD-1", 10, 5m));
        InventoryStockService.Apply(data, january.LineItems, january, isPurchase: true);
        data.Expenses.Add(january);
        var march = new Expense
        {
            Id = "PUR-2", Date = new DateTime(2026, 3, 5), OriginalCurrency = "USD", Total = 80m, Amount = 80m,
            LineItems = [Line("PRD-1", 10, 8m)]
        };
        InventoryStockService.Apply(data, march.LineItems, march, isPurchase: true);
        data.Expenses.Add(march);
        ReturnPartOf(data, january, new DateTime(2026, 4, 1));

        InventoryStockService.ApplyEdit(data, march.LineItems, [], march, isPurchase: true, "Expense deleted");

        Assert.Equal(5m, data.Inventory.Single().UnitCost);
    }
}
