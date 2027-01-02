using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Services;
using ArgoBooks.Tests.Services.Integrations;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>The rows of the Shopify preview, for an Ontario company that keeps its books in CAD and sells in CAD, so no rate is needed.</summary>
public class ShopifyPreviewRowsTests
{
    private readonly CompanyData _data = ShopifyTestData.Ontario();
    private readonly SalesTaxRulesService _rules = ShopifyTestData.Rules();

    /// <summary>The mockup's sync: 14 Ontario orders, 3 Quebec orders and 1 Texas export, 2 refunds, fees and a payout.</summary>
    private static ShopifySyncPreview MockupPreview(int held = 0)
    {
        var ontario = Enumerable.Range(0, 14).Select(i => ShopifyTestData.Order($"#{1001 + i}") with
        {
            Tax = i == 0 ? 1521 : 1518,
            Total = 13000,
            Fees = i == 0 ? [new ShopifyFee(6363, 827)] : []
        });
        var quebec = Enumerable.Range(0, 3).Select(i => ShopifyTestData.Load("quebec") with
        {
            Id = $"gid://shopify/Order/{2001 + i}",
            Name = $"#{2001 + i}",
            Tax = i == 0 ? 1374 : 1373,
            Total = 15000
        });
        var texas = ShopifyTestData.Load("texas") with { Total = 7000 };
        var orders = ontario.Concat(quebec).Append(texas).ToList();

        return new ShopifySyncPreview(
            orders,
            [ShopifyTestData.Refund(orders[0], 5000), ShopifyTestData.Refund(orders[1], 4605, "gid://shopify/Refund/2")],
            [ShopifyTestData.Payout()],
            held, null, null);
    }

    [Fact]
    public void MockupCase_RowsInOrder()
    {
        var rows = ShopifyPreviewRows.Build(MockupPreview(), _data, 0, _rules);

        Assert.Equal(
            [
                new ShopifyPreviewRow("18 orders → Revenue", "$2,340.00", false),
                new ShopifyPreviewRow("HST 13% (ON), on 14 orders", "$212.55", true),
                new ShopifyPreviewRow("GST 5% + QST 9.975%, on 3 orders", "$41.20", true),
                new ShopifyPreviewRow("Zero-rated export, on 1 order", "$0.00", true),
                new ShopifyPreviewRow("2 refunds → linked to their orders", "−$96.05", false),
                new ShopifyPreviewRow("Shopify fees → Expenses", "$71.90", false),
                new ShopifyPreviewRow("1 payout → Banking, ready to match", "$1,980.40", false)
            ],
            rows);
    }

    [Fact]
    public void Build_LeavesTheBooksAsTheyWere()
    {
        int codes = _data.TaxCodes.Count;

        ShopifyPreviewRows.Build(ShopifyTestData.Preview([ShopifyTestData.Levy()]), _data, 0, _rules);

        Assert.Equal(codes, _data.TaxCodes.Count);
        Assert.Empty(_data.Customers);
    }

    [Fact]
    public void HeldOrders_AddNote()
    {
        var rows = ShopifyPreviewRows.Build(MockupPreview(held: 6), _data, 2, _rules);

        Assert.Equal(new ShopifyPreviewRow("6 more orders this month wait for a paid plan.", string.Empty, false), rows[^2]);
        Assert.Equal(new ShopifyPreviewRow("2 items are dated in a filed sales tax return and are left out.", string.Empty, false), rows[^1]);
    }

    [Fact]
    public void FeesInAnotherCurrency_AddNote()
    {
        var unknown = ShopifyTestData.Order("#1001") with { Fees = [], FeesUnknown = true };

        var one = ShopifyPreviewRows.Build(ShopifyTestData.Preview([unknown, ShopifyTestData.Order("#1002")]), _data, 0, _rules);
        var two = ShopifyPreviewRows.Build(
            ShopifyTestData.Preview([unknown, ShopifyTestData.Order("#1002") with { Fees = [], FeesUnknown = true }]), _data, 0, _rules);

        Assert.Equal(new ShopifyPreviewRow("Shopify fees on 1 order are in another currency and are left out.", string.Empty, false), one[^1]);
        Assert.Equal(new ShopifyPreviewRow("Shopify fees on 2 orders are in another currency and are left out.", string.Empty, false), two[^1]);
        Assert.DoesNotContain(ShopifyPreviewRows.Build(ShopifyTestData.Preview([ShopifyTestData.Order()]), _data, 0, _rules), r => r.Label.Contains("currency"));
    }

    [Fact]
    public void GiftCards_LeftOutOfTheSalesWithANote()
    {
        var plain = ShopifyTestData.Order("#1001");
        var mixed = ShopifyTestData.Order("#1002") with
        {
            Lines = [.. plain.Lines, ShopifyTestData.GiftCard()],
            Subtotal = plain.Subtotal + 5000,
            Total = plain.Total + 5000
        };
        var cardOnly = ShopifyTestData.GiftCardOrder("#1003");

        var rows = ShopifyPreviewRows.Build(ShopifyTestData.Preview([plain, mixed, cardOnly]), _data, 0, _rules);

        Assert.Equal(
            [
                new ShopifyPreviewRow("2 orders → Revenue", "$248.60", false),
                new ShopifyPreviewRow("HST 13% (ON), on 2 orders", "$28.60", true),
                new ShopifyPreviewRow("Shopify fees → Expenses", "$10.57", false),
                new ShopifyPreviewRow("Gift cards sold on 2 orders count as sales when they are spent.", string.Empty, false)
            ],
            rows);
    }

    [Fact]
    public void OneOrder_Singular()
    {
        var order = ShopifyTestData.Order();
        var preview = new ShopifySyncPreview([order], [ShopifyTestData.Refund(order)], [], 1, null, null);

        var rows = ShopifyPreviewRows.Build(preview, _data, 1, _rules);

        Assert.Equal(
            [
                new ShopifyPreviewRow("1 order → Revenue", "$124.30", false),
                new ShopifyPreviewRow("HST 13% (ON), on 1 order", "$14.30", true),
                new ShopifyPreviewRow("1 refund → linked to its order", "−$10.00", false),
                new ShopifyPreviewRow("Shopify fees → Expenses", "$4.41", false),
                new ShopifyPreviewRow("1 more order this month waits for a paid plan.", string.Empty, false),
                new ShopifyPreviewRow("1 item is dated in a filed sales tax return and is left out.", string.Empty, false)
            ],
            rows);
    }
}
