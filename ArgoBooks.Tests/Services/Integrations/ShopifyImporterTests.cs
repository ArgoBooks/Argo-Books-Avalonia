using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.Integrations;

/// <summary>Orders, refunds and payouts shaped as argorobots.com sends them, for an Ontario company that files with the CRA.</summary>
internal static class ShopifyTestData
{
    public static readonly DateTime Date = new(2027, 3, 15);

    public static CompanyData Ontario()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Canada";
        data.Settings.Company.ProvinceState = "Ontario";
        data.Settings.Localization.Currency = "CAD";
        data.Settings.Company.SalesTaxRegistrations.Add(
            new TaxRegistration { Id = Guid.NewGuid().ToString("N"), Country = "CA", AgencyId = "ca-cra", IsHome = true });
        return data;
    }

    public static SalesTaxRulesService Rules() => SalesTaxTestRules.Service("CA");

    public static ShopifyOrder Load(string name)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Shopify", $"{name}.json");
        return JsonSerializer.Deserialize<ShopifyOrder>(File.ReadAllText(path))
               ?? throw new InvalidOperationException($"Fixture {name} is empty.");
    }

    /// <summary>Two mugs at 50.00 with 10.00 shipping, all at HST 13%: 124.30, with a Shopify Payments fee of 3.90 and 0.51 tax.</summary>
    public static ShopifyOrder Order(string name = "#1001", string customer = "Jane Doe", string processedOn = "2027-03-15", string? id = null) =>
        Load("ontario") with
        {
            Id = id ?? "gid://shopify/Order/" + name.TrimStart('#'),
            Name = name,
            CustomerName = customer,
            ProcessedOn = processedOn,
            Shipping = 1000,
            ShippingTaxLines = [new ShopifyTaxLine("HST", 13, 130)],
            Tax = 1430,
            Total = 12430,
            Fees = [new ShopifyFee(390, 51)]
        };

    /// <summary>A Special levy of 2% that no code in the CA rules pairs with, so the mapper makes a custom code for it.</summary>
    public static ShopifyOrder Levy(string name = "#1007") =>
        Load("levy") with { Id = "gid://shopify/Order/" + name.TrimStart('#'), Name = name };

    public static ShopifyRefund Refund(ShopifyOrder order, long amount = 1000, string id = "gid://shopify/Refund/1", string createdOn = "2027-03-20") =>
        new(id, order.Id, order.Name, createdOn, amount, 115, order.Currency);

    /// <summary>A gift card being sold, which Shopify charges no tax on.</summary>
    public static ShopifyLine GiftCard(long price = 5000) => new("Gift Card", null, 1, price, 0, [], "$50", IsGiftCard: true);

    /// <summary>An order of nothing but a gift card, paid by card, so Shopify Payments takes a fee of 1.75.</summary>
    public static ShopifyOrder GiftCardOrder(string name = "#1003", long price = 5000) =>
        Load("ontario") with
        {
            Id = "gid://shopify/Order/" + name.TrimStart('#'),
            Name = name,
            Subtotal = price,
            Tax = 0,
            Total = price,
            Lines = [GiftCard(price)],
            Fees = [new ShopifyFee(175, 0)]
        };

    public static ShopifyPayout Payout(string id = "gid://shopify/ShopifyPaymentsPayout/7", long net = 198040, string issuedOn = "2027-03-18") =>
        new(id, issuedOn, "paid", net, "CAD", 2);

    public static ShopifySyncPreview Preview(
        IReadOnlyList<ShopifyOrder>? orders = null,
        IReadOnlyList<ShopifyRefund>? refunds = null,
        IReadOnlyList<ShopifyPayout>? payouts = null) =>
        new(orders ?? [], refunds ?? [], payouts ?? [], 0, null, null);
}

public class ShopifyImporterTests
{
    private readonly CompanyData _data = ShopifyTestData.Ontario();
    private readonly SalesTaxRulesService _rules = ShopifyTestData.Rules();

    private ShopifyImportCreation Import(ShopifySyncPreview preview)
    {
        var creation = new ShopifyImportCreation { Pre = _data.IdCounters.Clone() };
        new ShopifyImporter(_rules).Import(_data, preview, creation);
        creation.Post = _data.IdCounters.Clone();
        return creation;
    }

    [Fact]
    public void Order_BecomesRevenue()
    {
        ShopifyImportCreation creation = Import(ShopifyTestData.Preview(
            [ShopifyTestData.Order("#1001"), ShopifyTestData.Order("#1002")]));

        Assert.Equal(2, _data.Revenues.Count);
        var revenue = _data.Revenues.Single(r => r.ReferenceNumber == "#1001");
        Assert.Equal(new DateTime(2027, 3, 15), revenue.Date);
        Assert.Equal("CAD", revenue.OriginalCurrency);
        Assert.Equal(100.00m, revenue.Subtotal);
        Assert.Equal(0m, revenue.Discount);
        Assert.Equal(10.00m, revenue.ShippingCost);
        Assert.Equal(14.30m, revenue.TaxAmount);
        Assert.Equal(124.30m, revenue.Total);
        Assert.Equal("CA:hst-on", revenue.TaxCodeId);
        var part = Assert.Single(revenue.TaxParts);
        Assert.Equal("ca-cra", part.AgencyId);
        Assert.Equal(14.30m, part.Amount);
        Assert.Equal(110.00m, part.Taxable);
        Assert.Equal("CA", revenue.SupplyPlace!.Country);
        Assert.Equal("ON", revenue.SupplyPlace.Region);
        Assert.False(revenue.PricesIncludeTax);
        Assert.Equal("shopify", revenue.ImportSource);
        Assert.Equal("Imported from Shopify", revenue.Notes);
        Assert.Equal("gid://shopify/Order/1001", revenue.ShopifyOrderId);
        Assert.True(ImportTracking.IsFromSync(revenue));
        Assert.Equal(RevenuePaymentStatus.Paid, revenue.PaymentStatus);

        var line = Assert.Single(revenue.LineItems);
        Assert.Equal("Mug", line.Description);
        Assert.Equal(2m, line.Quantity);
        Assert.Equal(50.00m, line.UnitPrice);
        Assert.Equal("CA:hst-on", line.TaxCodeId);
        var product = _data.Products.Single(p => p.Id == line.ProductId);
        Assert.Equal("Mug", product.Name);
        Assert.Equal("Shopify sales", _data.Categories.Single(c => c.Id == product.CategoryId).Name);

        var jane = Assert.Single(_data.Customers, c => c.Name == "Jane Doe");
        Assert.All(_data.Revenues, r => Assert.Equal(jane.Id, r.CustomerId));
        Assert.Contains(jane, creation.Entities);
        Assert.Equal(2, creation.Revenues.Count);
        Assert.Equal(new[] { "gid://shopify/Order/1001", "gid://shopify/Order/1002" }, creation.ClaimedOrderIds);
    }

    [Fact]
    public void Order_FindsProductBySkuBeforeTitle()
    {
        var bySku = new ArgoBooks.Core.Models.Entities.Product { Id = "PRD-900", Name = "Stoneware cup", Sku = "MUG-1", Type = CategoryType.Revenue };
        var byTitle = new ArgoBooks.Core.Models.Entities.Product { Id = "PRD-901", Name = "Mug", Type = CategoryType.Revenue };
        _data.Products.Add(bySku);
        _data.Products.Add(byTitle);
        ShopifyOrder order = ShopifyTestData.Order();
        order = order with { Lines = [order.Lines[0] with { Sku = "MUG-1" }] };

        Import(ShopifyTestData.Preview([order]));

        Assert.Equal("PRD-900", Assert.Single(_data.Revenues).LineItems[0].ProductId);
        Assert.Equal(2, _data.Products.Count);
    }

    [Fact]
    public void TaxIncludedOrder_KeepsTheTaxInsideItsPrices()
    {
        Import(ShopifyTestData.Preview([ShopifyTestData.Load("included")]));

        var revenue = Assert.Single(_data.Revenues);
        Assert.True(revenue.PricesIncludeTax);
        Assert.Equal(113.00m, revenue.Subtotal);
        Assert.Equal(13.00m, revenue.TaxAmount);
        Assert.Equal(113.00m, revenue.Total);
        Assert.Equal(revenue.Total, revenue.Subtotal - revenue.Discount + revenue.ShippingCost);
        var line = Assert.Single(revenue.LineItems);
        Assert.Equal(113.00m, line.Subtotal);
        Assert.Equal(13.00m, line.TaxAmount);
    }

    [Fact]
    public void TaxExcludedOrder_LineTaxIsShopifys()
    {
        Import(ShopifyTestData.Preview([ShopifyTestData.Order()]));

        var revenue = Assert.Single(_data.Revenues);
        Assert.Equal(13.00m, revenue.LineItems[0].TaxAmount);
        Assert.Equal(revenue.Total, revenue.Subtotal - revenue.Discount + revenue.ShippingCost + revenue.TaxAmount);
    }

    [Fact]
    public void LineAndShippingDiscounts_TotalsMatchShopify()
    {
        ShopifyOrder order = ShopifyTestData.Load("free-shipping");

        Import(ShopifyTestData.Preview([order]));

        var revenue = Assert.Single(_data.Revenues);
        Assert.Equal(10.00m, revenue.LineItems[0].Discount);
        Assert.Equal(90.00m, revenue.LineItems[0].Subtotal);
        Assert.Equal(90.00m, revenue.Subtotal);
        Assert.Equal(10.00m, revenue.Discount);
        Assert.Equal(10.00m, revenue.ShippingCost);
        Assert.Equal(11.70m, revenue.TaxAmount);
        Assert.Equal(101.70m, revenue.Total);
        Assert.Equal(revenue.Total, revenue.Subtotal - revenue.Discount + revenue.ShippingCost + revenue.TaxAmount);
    }

    [Fact]
    public void Variants_AreSeparateProducts()
    {
        ShopifyLine shirt = ShopifyTestData.Order().Lines[0] with { Title = "T-shirt", Quantity = 1, Sku = null };
        ShopifyOrder order = ShopifyTestData.Order() with
        {
            Lines = [shirt with { VariantTitle = "S" }, shirt with { VariantTitle = "M" }, shirt with { VariantTitle = "L" }, shirt with { VariantTitle = "M" }]
        };

        Import(ShopifyTestData.Preview([order]));

        Assert.Equal(new[] { "T-shirt - L", "T-shirt - M", "T-shirt - S" }, _data.Products.Select(p => p.Name).Order());
        var lines = Assert.Single(_data.Revenues).LineItems;
        Assert.Equal(lines[1].ProductId, lines[3].ProductId);
        Assert.NotEqual(lines[0].ProductId, lines[1].ProductId);
        Assert.Equal("T-shirt - S", lines[0].Description);
    }

    [Fact]
    public void DefaultVariant_KeepsTheProductTitle()
    {
        ShopifyOrder order = ShopifyTestData.Order();
        order = order with { Lines = [order.Lines[0] with { VariantTitle = "Default Title" }] };

        Import(ShopifyTestData.Preview([order]));

        Assert.Equal("Mug", Assert.Single(_data.Products).Name);
    }

    [Fact]
    public void Fees_BecomeOneExpense()
    {
        ShopifyOrder order = ShopifyTestData.Order() with { Fees = [new ShopifyFee(300, 40), new ShopifyFee(90, 11)] };

        ShopifyImportCreation creation = Import(ShopifyTestData.Preview([order]));

        var fee = Assert.Single(_data.Expenses);
        Assert.Equal("Shopify Payments fee", fee.Description);
        Assert.Equal("Shopify", _data.Suppliers.Single(s => s.Id == fee.SupplierId).Name);
        Assert.Equal(3.90m, fee.Amount);
        Assert.Equal(0.51m, fee.TaxAmount);
        Assert.Equal(4.41m, fee.Total);
        Assert.Equal("#1001", fee.ReferenceNumber);
        Assert.Equal("CAD", fee.OriginalCurrency);
        Assert.Equal(0.51m, TaxPartMath.Tax(fee.TaxParts));
        Assert.Equal("CA:hst-on", fee.TaxCodeId);
        Assert.Contains(fee, creation.Expenses);
    }

    [Fact]
    public void AFeeWithNoTax_GetsTheHomeNoTaxCode()
    {
        ShopifyOrder order = ShopifyTestData.Order() with { Fees = [new ShopifyFee(390, 0)] };

        Import(ShopifyTestData.Preview([order]));

        var fee = Assert.Single(_data.Expenses);
        Assert.Equal("CA:none", fee.TaxCodeId);
        Assert.Empty(fee.TaxParts);
        Assert.Equal(0m, fee.TaxAmount);
        Assert.Equal(3.90m, fee.Total);
    }

    [Fact]
    public void NoFees_NoExpense()
    {
        Import(ShopifyTestData.Preview([ShopifyTestData.Order() with { Fees = null!, FeesUnknown = true }]));

        Assert.Single(_data.Revenues);
        Assert.Empty(_data.Expenses);
    }

    [Fact]
    public void Refund_LinksToOrder()
    {
        ShopifyOrder order = ShopifyTestData.Order();

        ShopifyImportCreation creation = Import(ShopifyTestData.Preview([order], [ShopifyTestData.Refund(order)]));

        var revenue = Assert.Single(_data.Revenues);
        var ret = Assert.Single(_data.Returns);
        Assert.Equal(revenue.Id, ret.OriginalTransactionId);
        Assert.Equal(10.00m, ret.RefundAmount);
        Assert.Equal(1.15m, ret.RefundTax);
        Assert.Equal(new DateTime(2027, 3, 20), ret.ReturnDate);
        Assert.Equal("Shopify refund gid://shopify/Refund/1", ret.Notes);
        Assert.NotNull(ReturnRefunds.Find(_data, ret));
        Assert.Contains(ret, creation.Returns);
        Assert.Equal(new[] { "gid://shopify/Refund/1" }, creation.ClaimedRefundIds);
    }

    [Fact]
    public void Refund_OnAnOrderFromAnEarlierSync_LinksToIt()
    {
        ShopifyOrder order = ShopifyTestData.Order();
        Import(ShopifyTestData.Preview([order]));

        ShopifyImportCreation later = Import(ShopifyTestData.Preview(refunds: [ShopifyTestData.Refund(order)]));

        Assert.Equal(_data.Revenues[0].Id, Assert.Single(_data.Returns).OriginalTransactionId);
        Assert.Single(later.ClaimedRefundIds);
    }

    [Fact]
    public void Refund_OnADeletedSale_IsClaimedWithoutAReturn()
    {
        ShopifyOrder order = ShopifyTestData.Order();
        Import(ShopifyTestData.Preview([order]));
        _data.Revenues.Clear();

        ShopifyImportCreation creation = Import(ShopifyTestData.Preview(refunds: [ShopifyTestData.Refund(order)]));

        Assert.Empty(_data.Returns);
        Assert.Equal(new[] { "gid://shopify/Refund/1" }, creation.ClaimedRefundIds);
        Assert.False(creation.AnyCreated);
    }

    [Fact]
    public void SameNameFromAnotherStore_IsImportedAndRefundsFindTheirOwnSale()
    {
        ShopifyOrder first = ShopifyTestData.Order("#1001");
        ShopifyOrder other = ShopifyTestData.Order("#1001", id: "gid://shopify/Order/9001");
        Import(ShopifyTestData.Preview([first]));

        ShopifyImportCreation creation = Import(ShopifyTestData.Preview([other], [ShopifyTestData.Refund(other)]));

        Assert.Equal(2, _data.Revenues.Count);
        Assert.Empty(creation.SkippedOrderIds);
        var sale = _data.Revenues.Single(r => r.ShopifyOrderId == other.Id);
        Assert.Equal(sale.Id, Assert.Single(_data.Returns).OriginalTransactionId);
    }

    [Fact]
    public void ShopifySaleWithNoIdStored_IsStillFoundByName()
    {
        ShopifyOrder order = ShopifyTestData.Order();
        Import(ShopifyTestData.Preview([order]));
        _data.Revenues[0].ShopifyOrderId = null;

        ShopifyImportCreation again = Import(ShopifyTestData.Preview([order], [ShopifyTestData.Refund(order)]));

        Assert.Single(_data.Revenues);
        Assert.Equal(new[] { order.Id }, again.SkippedOrderIds);
        Assert.Equal(_data.Revenues[0].Id, Assert.Single(_data.Returns).OriginalTransactionId);
    }

    [Fact]
    public void Payout_IsRemembered()
    {
        ShopifyImportCreation creation = Import(ShopifyTestData.Preview(payouts: [ShopifyTestData.Payout()]));

        var payout = Assert.Single(_data.Settings.Integrations.Shopify.ImportedPayouts);
        Assert.Equal("gid://shopify/ShopifyPaymentsPayout/7", payout.PayoutId);
        Assert.Equal(198040, payout.AmountCents);
        Assert.Equal("CAD", payout.Currency);
        Assert.Equal(new DateTime(2027, 3, 18), payout.Date);
        Assert.Same(payout, Assert.Single(creation.Payouts));
        Assert.Equal(new[] { "gid://shopify/ShopifyPaymentsPayout/7" }, creation.ClaimedPayoutIds);
    }

    [Fact]
    public void OrderAlreadyInBooks_IsSkipped()
    {
        ShopifyOrder order = ShopifyTestData.Order();
        Import(ShopifyTestData.Preview([order], [ShopifyTestData.Refund(order)], [ShopifyTestData.Payout()]));

        ShopifyImportCreation again = Import(ShopifyTestData.Preview([order], [ShopifyTestData.Refund(order)], [ShopifyTestData.Payout()]));

        Assert.Single(_data.Revenues);
        Assert.Single(_data.Expenses);
        Assert.Single(_data.Returns);
        Assert.Single(_data.Settings.Integrations.Shopify.ImportedPayouts);
        Assert.False(again.AnyCreated);
        Assert.Equal(new[] { order.Id }, again.ClaimedOrderIds);
        Assert.Single(again.ClaimedRefundIds);
        Assert.Single(again.ClaimedPayoutIds);
        Assert.True(again.EveryOrderWasInTheBooks);
    }

    [Fact]
    public void LevyOrder_RecordsItsCustomCode()
    {
        ShopifyImportCreation creation = Import(ShopifyTestData.Preview([ShopifyTestData.Levy()]));

        TaxCode code = Assert.Single(creation.TaxCodes);
        Assert.Contains(code, _data.TaxCodes);
        Assert.Equal(code.Id, Assert.Single(_data.Revenues).TaxCodeId);
    }

    // A phone receipt can be given a code a sync made while that sync is still the last step to undo.
    [Fact]
    public void UndoingASync_KeepsACodeItMadeThatAnotherRecordNowNames()
    {
        ShopifyImportCreation creation = Import(ShopifyTestData.Preview([ShopifyTestData.Levy()]));
        TaxCode code = Assert.Single(creation.TaxCodes);
        _data.Expenses.Add(new ArgoBooks.Core.Models.Transactions.Expense { Id = "PUR-9", Date = ShopifyTestData.Date, TaxCodeId = code.Id });

        creation.Undo(_data);

        Assert.Empty(_data.Revenues);
        Assert.Contains(code, _data.TaxCodes);
    }

    [Fact]
    public void UndoingASync_TakesAwayACodeItMadeThatNothingNames()
    {
        ShopifyImportCreation creation = Import(ShopifyTestData.Preview([ShopifyTestData.Levy()]));
        TaxCode code = Assert.Single(creation.TaxCodes);

        creation.Undo(_data);

        Assert.DoesNotContain(code, _data.TaxCodes);
    }

    [Fact]
    public void ASaleWithNoTax_GetsTheSameCodeFromShopifyAsFromStripe()
    {
        ShopifyOrder order = ShopifyTestData.Load("ontario") with
        {
            Tax = 0,
            Total = 10000,
            Lines = [new ShopifyLine("Mug", null, 2, 5000, 0, [])],
            Fees = []
        };
        Import(ShopifyTestData.Preview([order]));

        var stripeData = ShopifyTestData.Ontario();
        var processed = new DateTimeOffset(ShopifyTestData.Date.AddHours(12)).ToUnixTimeSeconds();
        new StripeDetailImporter(_rules).ImportCharges(stripeData,
            [new StripeChargeDetail("ch_1", processed, 10000, 0, "cad", "Sam Buyer", null, "Mug", 0, 0, 0, TaxReported: true)]);

        var shopifySale = Assert.Single(_data.Revenues);
        var stripeSale = Assert.Single(stripeData.Revenues);
        Assert.Equal("CA:none", shopifySale.TaxCodeId);
        Assert.Equal(shopifySale.TaxCodeId, stripeSale.TaxCodeId);
        Assert.Equal(0m, stripeSale.TaxAmount);
        Assert.Empty(stripeSale.TaxParts);
    }

    [Fact]
    public void GiftCardBoughtThenSpent_IsASaleOnlyWhenSpent()
    {
        ShopifyOrder bought = ShopifyTestData.GiftCardOrder("#1001");
        ShopifyOrder spent = ShopifyTestData.Order("#1002", processedOn: "2027-04-15") with { Fees = [] };

        ShopifyImportCreation first = Import(ShopifyTestData.Preview([bought]));
        Import(ShopifyTestData.Preview([spent]));

        var sale = Assert.Single(_data.Revenues);
        Assert.Equal("#1002", sale.ReferenceNumber);
        Assert.Equal(124.30m, sale.Total);
        Assert.Equal("Mug", Assert.Single(_data.Products).Name);
        var fee = Assert.Single(_data.Expenses);
        Assert.Equal("#1001", fee.ReferenceNumber);
        Assert.Equal(1.75m, fee.Total);
        Assert.Equal(new[] { bought.Id }, first.ClaimedOrderIds);
        Assert.Empty(first.SkippedOrderIds);
    }

    [Fact]
    public void OnlyAGiftCardAndNoFee_IsClaimedWithNothingMade()
    {
        ShopifyOrder bought = ShopifyTestData.GiftCardOrder() with { Fees = [] };

        ShopifyImportCreation creation = Import(ShopifyTestData.Preview([bought]));

        Assert.Empty(_data.Revenues);
        Assert.Empty(_data.Expenses);
        Assert.Empty(_data.Products);
        Assert.False(creation.AnyCreated);
        Assert.Equal(new[] { bought.Id }, creation.ClaimedOrderIds);
        Assert.Equal(new[] { bought.Id }, creation.SkippedOrderIds);
        Assert.True(creation.EveryOrderWasInTheBooks);
    }

    // A sync that fails to claim its orders offers them again, and an order of only gift cards has no sale to show it is in the books.
    [Fact]
    public void OnlyAGiftCard_OfferedAgain_KeepsItsOneFee()
    {
        ShopifyOrder bought = ShopifyTestData.GiftCardOrder();
        Import(ShopifyTestData.Preview([bought]));

        ShopifyImportCreation again = Import(ShopifyTestData.Preview([bought]));

        Assert.Single(_data.Expenses);
        Assert.False(again.AnyCreated);
        Assert.Equal(new[] { bought.Id }, again.SkippedOrderIds);
        Assert.True(again.EveryOrderWasInTheBooks);
    }

    [Fact]
    public void GiftCardSoldBesideGoods_IsLeftOutOfTheSale()
    {
        ShopifyOrder order = ShopifyTestData.Order();
        order = order with { Lines = [.. order.Lines, ShopifyTestData.GiftCard()], Subtotal = order.Subtotal + 5000, Total = order.Total + 5000 };

        Import(ShopifyTestData.Preview([order]));

        var revenue = Assert.Single(_data.Revenues);
        Assert.Equal("Mug", Assert.Single(revenue.LineItems).Description);
        Assert.Equal(100.00m, revenue.Subtotal);
        Assert.Equal(0m, revenue.Discount);
        Assert.Equal(14.30m, revenue.TaxAmount);
        Assert.Equal(124.30m, revenue.Total);
        Assert.Equal(revenue.Total, revenue.Subtotal - revenue.Discount + revenue.ShippingCost + revenue.TaxAmount);
        Assert.Single(_data.Products);
        Assert.Equal(4.41m, Assert.Single(_data.Expenses).Total);
    }

    [Fact]
    public void GiftCardOnATaxIncludedOrder_IsLeftOutOfTheSale()
    {
        ShopifyOrder order = ShopifyTestData.Load("included");
        order = order with { Lines = [.. order.Lines, ShopifyTestData.GiftCard()], Subtotal = order.Subtotal + 5000, Total = order.Total + 5000 };

        Import(ShopifyTestData.Preview([order]));

        var revenue = Assert.Single(_data.Revenues);
        Assert.True(revenue.PricesIncludeTax);
        Assert.Equal(113.00m, revenue.Subtotal);
        Assert.Equal(13.00m, revenue.TaxAmount);
        Assert.Equal(113.00m, revenue.Total);
    }

    [Fact]
    public void FullRefund_ReturnsTheWholeSale()
    {
        ShopifyOrder order = ShopifyTestData.Order();
        var refund = new ShopifyRefund("gid://shopify/Refund/1", order.Id, order.Name, "2027-03-20", 12430, 1430, "CAD");

        Import(ShopifyTestData.Preview([order], [refund]));

        var revenue = Assert.Single(_data.Revenues);
        var ret = Assert.Single(_data.Returns);
        Assert.Equal((true, true), TransactionReturns.ReturnedState(_data, revenue));
        var item = Assert.Single(ret.Items);
        Assert.Equal(0, item.LineIndex);
        Assert.Equal(2m, item.Quantity);
        Assert.Equal(revenue.LineItems[0].ProductId, item.ProductId);
        Assert.True(ret.IncludesShipping);
        Assert.Equal(124.30m, ret.RefundAmount);
        Assert.Equal(14.30m, ret.RefundTax);
    }

    [Fact]
    public void PartialRefund_LeavesTheSalePartlyReturned()
    {
        ShopifyOrder order = ShopifyTestData.Order();

        Import(ShopifyTestData.Preview([order], [ShopifyTestData.Refund(order)]));

        Assert.Equal((true, false), TransactionReturns.ReturnedState(_data, Assert.Single(_data.Revenues)));
        var ret = Assert.Single(_data.Returns);
        Assert.Empty(ret.Items);
        Assert.False(ret.IncludesShipping);
    }

    [Fact]
    public void RefundsThatReachTheTotal_ReturnTheWholeSale()
    {
        ShopifyOrder order = ShopifyTestData.Order();
        Import(ShopifyTestData.Preview([order], [ShopifyTestData.Refund(order, 10000)]));
        Assert.Equal((true, false), TransactionReturns.ReturnedState(_data, Assert.Single(_data.Revenues)));

        Import(ShopifyTestData.Preview(refunds: [ShopifyTestData.Refund(order, 2430, "gid://shopify/Refund/2", "2027-03-22")]));

        Assert.Equal((true, true), TransactionReturns.ReturnedState(_data, Assert.Single(_data.Revenues)));
        var last = Assert.Single(_data.Returns, r => r.Notes == ShopifyImporter.RefundNotePrefix + "gid://shopify/Refund/2");
        Assert.Equal(2m, Assert.Single(last.Items).Quantity);
    }
}
