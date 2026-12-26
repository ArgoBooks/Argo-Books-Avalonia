using ArgoBooks.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>The Revenue page banner that says what the store has waiting.</summary>
public class ShopifyBannerTextTests
{
    [Theory]
    [InlineData(18, 2, 1, "18 new Shopify orders, 2 refunds and 1 payout are ready to bring in.")]
    [InlineData(1, 0, 0, "1 new Shopify order is ready to bring in.")]
    [InlineData(3, 1, 0, "3 new Shopify orders and 1 refund are ready to bring in.")]
    [InlineData(0, 0, 2, "2 Shopify payouts are ready to bring in.")]
    [InlineData(0, 1, 1, "1 Shopify refund and 1 payout are ready to bring in.")]
    public void For_NamesEachKindWaiting(int orders, int refunds, int payouts, string expected)
    {
        Assert.Equal(expected, ShopifyBannerText.For(orders, refunds, payouts));
    }

    [Fact]
    public void For_NothingWaiting_IsEmpty()
    {
        Assert.Equal(string.Empty, ShopifyBannerText.For(0, 0, 0));
    }
}
