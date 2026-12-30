using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// A loss of bought goods takes back the purchase tax claimed on the lost share where the law asks for it, on the return for
/// the period the loss was discovered, and takes the goods out of stock; undoing it puts both back (docs/Calculations.md §10, §14, §17).
/// </summary>
[Collection("ExchangeRateSingleton")]
public class LossInputTaxTests
{
    private static readonly SalesTaxRulesService Rules = SalesTaxTestRules.Service("IN", "CN", "CA");

    private static readonly SalesTaxPeriods.Period Q1 = new(new DateTime(2027, 1, 1), new DateTime(2027, 3, 31), null);
    private static readonly SalesTaxPeriods.Period Q2 = new(new DateTime(2027, 4, 1), new DateTime(2027, 6, 30), null);

    private static readonly DateTime Bought = new(2027, 1, 10);
    private static readonly DateTime Found = new(2027, 2, 20);

    private static TaxRegistration Registration(string country, string agencyId) => new()
    {
        Id = country.ToLowerInvariant(), Country = country, AgencyId = agencyId, Frequency = SalesTaxFrequency.Quarterly,
        IsHome = true, FilingMethodId = "regular"
    };

    // Five chairs at 1,000.00 and two desks at 500.00, 6,000.00 before tax, with the code's tax on top.
    private static Expense Purchase(CompanyData data, string codeId, string currency)
    {
        List<RecordedTaxPart> parts = TaxPartMath.Compute(new TaxCodeCatalog(data, Rules).Resolve(codeId, Bought)!, 6000m, amountIncludesTax: false);
        decimal tax = TaxPartMath.Tax(parts);
        var purchase = new Expense
        {
            Id = "PUR-1", Date = Bought, OriginalCurrency = currency, Amount = 6000m, TaxAmount = tax, TaxAmountUSD = tax,
            Total = 6000m + tax, TotalUSD = 6000m + tax, TaxCodeId = codeId, TaxParts = parts,
            LineItems =
            [
                new LineItem { Description = "Chair", ProductId = "PRD-1", Quantity = 5, UnitPrice = 1000m },
                new LineItem { Description = "Desk", ProductId = "PRD-2", Quantity = 2, UnitPrice = 500m }
            ]
        };
        data.Expenses.Add(purchase);
        return purchase;
    }

    private static (CompanyData Data, TaxRegistration Reg, Expense Purchase) India()
    {
        TaxRegistration reg = Registration("IN", "in-gst");
        CompanyData data = SalesTaxSchemesTests.Company("India", "MH", "INR", reg);
        return (data, reg, Purchase(data, "IN:cgst-sgst-18", "INR"));
    }

    private static (CompanyData Data, TaxRegistration Reg, Expense Purchase) China()
    {
        TaxRegistration reg = Registration("CN", "cn-sta");
        CompanyData data = SalesTaxSchemesTests.Company("China", null, "CNY", reg);
        return (data, reg, Purchase(data, "CN:vat-13", "CNY"));
    }

    private static List<LostDamaged> Lose(CompanyData data, Transaction transaction, decimal chairs, LostDamagedReason reason, DateTime? found = null) =>
        TransactionLosses.Record(data, transaction, new Dictionary<int, decimal> { [0] = chairs }, reason, "", found ?? Found, Rules);

    private static decimal Reversed(RegistrationAmounts amounts) => amounts.Parts.Sum(p => p.Reversed);

    // CGST Act s.17(5)(h): no input tax credit on goods lost, stolen, destroyed or written off; two of seven units' worth of 6,000.00 is a third.
    [Fact]
    public void India_LosingTwoChairs_TakesBackAThirdOfTheGstClaimed()
    {
        var (data, reg, purchase) = India();

        Lose(data, purchase, 2, LostDamagedReason.Damaged);
        RegistrationAmounts amounts = SalesTaxReturns.For(data, reg, Q1, rules: Rules);

        Assert.Equal(1080m, amounts.Parts.Sum(p => p.ClaimedBack));
        Assert.Equal([("CGST", 180m), ("SGST/UTGST", 180m)], amounts.Parts.Select(p => (p.Name, p.Reversed)).OrderBy(p => p.Name));
        Assert.Equal(-720m, amounts.Owed);
    }

    // GSTR-3B Table 4(B)(1) reports the reversal in the period the loss is found, not the period of the purchase.
    [Fact]
    public void India_TheReversal_FallsInThePeriodTheLossWasFound()
    {
        var (data, reg, purchase) = India();

        Lose(data, purchase, 2, LostDamagedReason.Lost, new DateTime(2027, 5, 3));

        Assert.Equal(0m, Reversed(SalesTaxReturns.For(data, reg, Q1, rules: Rules)));
        Assert.Equal(360m, Reversed(SalesTaxReturns.For(data, reg, Q2, rules: Rules)));
        Assert.Equal(360m, SalesTaxReturns.For(data, reg, Q2, rules: Rules).Owed);
    }

    [Fact]
    public void India_UndoingTheLoss_GivesTheClaimBack_AndRedoTakesItAgain()
    {
        var (data, reg, purchase) = India();
        List<LostDamaged> records = Lose(data, purchase, 2, LostDamagedReason.Stolen);

        TransactionLosses.Change change = TransactionLosses.Remove(data, records);
        Assert.Empty(data.LostDamaged);
        Assert.Equal(0m, Reversed(SalesTaxReturns.For(data, reg, Q1, rules: Rules)));
        Assert.Equal(-1080m, SalesTaxReturns.For(data, reg, Q1, rules: Rules).Owed);

        change.PutBack(data);
        Assert.Equal(360m, Reversed(SalesTaxReturns.For(data, reg, Q1, rules: Rules)));
    }

    [Fact]
    public void India_AFiledReturn_KeepsWhatItTookBack()
    {
        var (data, reg, purchase) = India();
        Lose(data, purchase, 2, LostDamagedReason.Expired);

        SalesTaxFiling filing = SalesTaxReturns.NewFiling(data, reg, Q1, Rules);

        Assert.Equal(360m, filing.Parts.Sum(p => p.Reversed));
        Assert.Equal(-720m, filing.Amount);
    }

    // The filed return reported what the loss took back, so undoing the loss or moving the day it was found would change that return.
    [Fact]
    public void India_AFiledReturn_LocksTheLossItCounted_AndNotOneFoundLater()
    {
        var (data, reg, purchase) = India();
        LostDamaged counted = Assert.Single(Lose(data, purchase, 2, LostDamagedReason.Expired));
        LostDamaged later = Assert.Single(Lose(data, purchase, 1, LostDamagedReason.Lost, new DateTime(2027, 5, 3)));
        SalesTaxFiling filing = SalesTaxReturns.NewFiling(data, reg, Q1, Rules);
        filing.Id = "STX-001";
        data.SalesTaxFilings.Add(filing);
        string Print() => FiledPeriodLock.Fingerprints(data, Rules)[filing.Id];

        Assert.Same(filing, FiledPeriodLock.LossLockingFiling(data, counted, Rules));
        Assert.Null(FiledPeriodLock.LossLockingFiling(data, later, Rules));
        string before = Print();

        later.DateDiscovered = new DateTime(2027, 3, 30);
        Assert.NotEqual(before, Print());
        later.DateDiscovered = new DateTime(2027, 5, 3);
        Assert.Equal(before, Print());

        counted.DateDiscovered = new DateTime(2027, 4, 2);
        Assert.NotEqual(before, Print());
        counted.DateDiscovered = Found;

        TransactionLosses.Remove(data, [counted]);
        Assert.NotEqual(before, Print());
    }

    // GST/HST input tax credits on goods later lost or stolen are kept.
    [Fact]
    public void Canada_ALoss_ChangesNoTax()
    {
        TaxRegistration reg = Registration("CA", "ca-cra");
        CompanyData data = SalesTaxSchemesTests.Company("Canada", "ON", "CAD", reg);
        Expense purchase = Purchase(data, "CA:hst-on", "CAD");
        RegistrationAmounts before = SalesTaxReturns.For(data, reg, Q1, rules: Rules);

        LostDamaged loss = Assert.Single(Lose(data, purchase, 2, LostDamagedReason.Stolen));
        RegistrationAmounts after = SalesTaxReturns.For(data, reg, Q1, rules: Rules);

        Assert.Null(loss.ReversedTax);
        Assert.Equal(0m, Reversed(after));
        Assert.Equal((-780m, before.Owed), (before.Owed, after.Owed));
    }

    // VAT Law Art. 22(3) and its Implementing Regulations Art. 19: theft through poor management is an abnormal loss, 13% of 2,000.00.
    [Fact]
    public void China_ATheft_TakesBackTheVatOnTheStolenShare()
    {
        var (data, reg, purchase) = China();

        Lose(data, purchase, 2, LostDamagedReason.Stolen);
        RegistrationAmounts amounts = SalesTaxReturns.For(data, reg, Q1, rules: Rules);

        Assert.Equal(260m, Reversed(amounts));
        Assert.Equal(-520m, amounts.Owed);
    }

    // A loss to a natural disaster is not an abnormal loss, so the VAT stays claimed.
    [Fact]
    public void China_DamagedGoods_KeepTheClaim()
    {
        var (data, reg, purchase) = China();

        LostDamaged loss = Assert.Single(Lose(data, purchase, 2, LostDamagedReason.Damaged));

        Assert.Null(loss.ReversedTax);
        Assert.Equal(0m, Reversed(SalesTaxReturns.For(data, reg, Q1, rules: Rules)));
    }

    // Goods lost after they were sold were the customer's, and the sale's tax is still owed.
    [Fact]
    public void India_ALossOnASale_ChangesNoTax()
    {
        var (data, reg, _) = India();
        Revenue sale = SalesTaxSchemesTests.Sale(data, Rules, "IN:cgst-sgst-18", 1000m, Bought, "INR");
        sale.LineItems = [new LineItem { Description = "Chair", Quantity = 1, UnitPrice = 1000m }];
        RegistrationAmounts before = SalesTaxReturns.For(data, reg, Q1, rules: Rules);

        LostDamaged loss = Assert.Single(TransactionLosses.Record(data, sale, new Dictionary<int, decimal> { [0] = 1 }, LostDamagedReason.Lost, "", Found, Rules));

        Assert.Null(loss.ReversedTax);
        Assert.Equal(before.Owed, SalesTaxReturns.For(data, reg, Q1, rules: Rules).Owed);
    }

    // A loss with no reversed tax stored leaves the whole claim in place.
    [Fact]
    public void India_ALossMarkedBefore_TakesNothingBack()
    {
        var (data, reg, purchase) = India();
        data.LostDamaged.Add(new LostDamaged
        {
            Id = "LOST-001", InventoryItemId = purchase.Id, ProductId = "PRD-1", LineIndex = 0, Quantity = 2,
            Reason = LostDamagedReason.Lost, DateDiscovered = Found, ValueLost = 2000m
        });

        Assert.Equal(-1080m, SalesTaxReturns.For(data, reg, Q1, rules: Rules).Owed);
    }

    private static CompanyData StockedCompany(out Expense purchase, out InventoryItem chairs)
    {
        var (data, _, bought) = India();
        data.Products.Add(new Product { Id = "PRD-1", Name = "Chair", TrackInventory = true });
        data.Locations.Add(new Location { Id = "LOC-1", Name = "Main" });
        data.Inventory.Add(chairs = new InventoryItem { Id = "INV-ITM-001", ProductId = "PRD-1", LocationId = "LOC-1", InStock = 0m, UnitCost = 0m });
        InventoryStockService.Apply(data, bought.LineItems, bought, isPurchase: true);
        purchase = bought;
        return data;
    }

    [Fact]
    public void LosingBoughtGoods_TakesThemOutOfStock_AndUndoPutsThemBack()
    {
        CompanyData data = StockedCompany(out Expense purchase, out InventoryItem chairs);
        Assert.Equal((5m, 1000m), (chairs.InStock, chairs.UnitCost));

        List<LostDamaged> records = Lose(data, purchase, 2, LostDamagedReason.Damaged);
        Assert.Equal(3m, chairs.InStock);
        Assert.Equal(3000m, InventoryValuationService.TotalValueAsOf(data, Found));
        StockAdjustment moved = Assert.Single(data.StockAdjustments, a => a.ReferenceNumber == records[0].Id);
        Assert.Equal((AdjustmentType.Remove, 2m), (moved.AdjustmentType, moved.Quantity));

        TransactionLosses.Change change = TransactionLosses.Remove(data, records);
        Assert.Equal(5m, chairs.InStock);
        Assert.DoesNotContain(data.StockAdjustments, a => a.ReferenceNumber == records[0].Id);

        change.PutBack(data);
        Assert.Equal(3m, chairs.InStock);
    }

    // The lost goods are on hand until the day they were found missing.
    [Fact]
    public void LostStock_IsOnHandUntilTheDayItWasFound()
    {
        CompanyData data = StockedCompany(out Expense purchase, out _);

        Lose(data, purchase, 2, LostDamagedReason.Lost);

        Assert.Equal(5000m, InventoryValuationService.TotalValueAsOf(data, Found.AddDays(-1)));
        Assert.Equal(3000m, InventoryValuationService.TotalValueAsOf(data, Found));
    }

    // A sale's goods left stock when they were sold.
    [Fact]
    public void LosingSoldGoods_MovesNoStock()
    {
        CompanyData data = StockedCompany(out _, out InventoryItem chairs);
        var sale = new Revenue
        {
            Id = "REV-1", Date = Bought, OriginalCurrency = "INR", Amount = 1500m, Total = 1500m, TotalUSD = 1500m,
            LineItems = [new LineItem { Description = "Chair", ProductId = "PRD-1", Quantity = 1, UnitPrice = 1500m }]
        };
        data.Revenues.Add(sale);
        InventoryStockService.Apply(data, sale.LineItems, sale, isPurchase: false);
        int adjustments = data.StockAdjustments.Count;

        TransactionLosses.Record(data, sale, new Dictionary<int, decimal> { [0] = 1 }, LostDamagedReason.Lost, "", Found, Rules);

        Assert.Equal(4m, chairs.InStock);
        Assert.Equal(adjustments, data.StockAdjustments.Count);
    }

    // A loss with no stock adjustment under its id took none out, so undoing it puts none back.
    [Fact]
    public void UndoingALossMarkedBefore_LeavesStockAlone()
    {
        CompanyData data = StockedCompany(out Expense purchase, out InventoryItem chairs);
        var old = new LostDamaged { Id = "LOST-001", InventoryItemId = purchase.Id, ProductId = "PRD-1", LineIndex = 0, Quantity = 2, DateDiscovered = Found };
        data.LostDamaged.Add(old);

        TransactionLosses.Remove(data, [old]);

        Assert.Equal(5m, chairs.InStock);
    }
}
