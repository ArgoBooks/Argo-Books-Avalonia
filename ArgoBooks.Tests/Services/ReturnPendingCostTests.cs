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
/// Goods a customer returns to stock come off cost of goods sold at what they cost. When that cost
/// was still waiting for its rate at the time of the return, the return takes it once it comes in.
/// </summary>
[Collection("ExchangeRateSingleton")]
public class ReturnPendingCostTests
{
    [Fact]
    public void ReturnMadeWhileTheCostWaits_TakesTheCostWhenItComesIn()
    {
        var data = new CompanyData();
        data.Locations.Add(new Location { Id = "LOC-1", Name = "Shop" });
        data.Products.Add(new Product { Id = "PRD-1", Name = "Flour", TrackInventory = true });
        data.Inventory.Add(new InventoryItem { Id = "INV-1", ProductId = "PRD-1", LocationId = "LOC-1", InStock = 3, IsPendingConversion = true });
        var queued = new PendingConversion
        {
            TransactionId = "INV-1", TransactionType = PendingConversionType.InventoryItem,
            OriginalCurrency = "EUR", TransactionDate = new DateTime(2026, 3, 1), Total = 10m
        };
        data.PendingConversions.Add(queued);
        var line = new LineItem { ProductId = "PRD-1", LocationId = "LOC-1", Quantity = 2, UnitPrice = 20m, IsCostOfGoodsPending = true, CostOfGoodsUSD = 0m };
        var sale = new Revenue { Id = "REV-1", Date = new DateTime(2026, 3, 2), OriginalCurrency = "USD", Total = 40m, LineItems = [line] };
        data.Revenues.Add(sale);

        var change = TransactionReturns.Record(data, sale, new TransactionReturns.Request(
            new Dictionary<int, decimal> { [0] = 1m }, Shipping: false, Fee: false, RestockingFee: 0m,
            MoveStock: true, Reason: "Damaged", Notes: "", Date: new DateTime(2026, 3, 5)));
        Assert.True(change.Record.Restocked);

        InventoryStockService.ApplyConvertedCost(data, queued, 1.25m);

        Assert.Equal(25m, line.CostOfGoodsUSD);
        Assert.Equal(12.5m, change.Record.CostOfGoodsReturnedUSD);
    }
}
