using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class BankMatchingShopifyPayoutTests
{
    private const string PayoutId = "gid://shopify/ShopifyPaymentsPayout/7";

    private static CompanyData CompanyWithPayout()
    {
        var data = new CompanyData();
        data.Settings.Localization.Currency = "CAD";
        data.Settings.Integrations.Shopify.ImportedPayouts.Add(
            new ShopifyPayoutRecord { PayoutId = PayoutId, AmountCents = 198040, Currency = "CAD", Date = new DateTime(2027, 3, 18) });
        return data;
    }

    [Fact]
    public void DepositMatchingPayout_IsIgnored()
    {
        var data = CompanyWithPayout();
        var line = new BankStatementLine { Id = "L1", Date = new DateTime(2027, 3, 20), Description = "SHOPIFY PAYMENTS", Amount = 1980.40m };

        new BankMatchingService().MatchDeterministic(new[] { line }, data, new BankMatchingOptions());

        Assert.Equal(BankLineMatchStatus.Ignored, line.MatchStatus);
        Assert.Equal("Shopify payout (already imported)", line.IgnoreReason);
        Assert.Equal(BankMatchingService.ShopifyPayoutIgnoreReason, line.IgnoreReason);
        Assert.Equal(PayoutId, line.ShopifyPayoutId);
        Assert.Null(line.StripePayoutId);
    }

    [Fact]
    public void OnePayoutClaimsOneDeposit()
    {
        var data = CompanyWithPayout();
        var matcher = new BankMatchingService();
        var payout = new BankStatementLine { Id = "P", Date = new DateTime(2027, 3, 19), Description = "SHOPIFY", Amount = 1980.40m };
        var transfer = new BankStatementLine { Id = "T", Date = new DateTime(2027, 3, 21), Description = "E-TRANSFER J SMITH", Amount = 1980.40m };

        matcher.MatchDeterministic(new[] { transfer, payout }, data, new BankMatchingOptions());
        var later = new BankStatementLine { Id = "T2", Date = new DateTime(2027, 3, 18), Description = "E-TRANSFER", Amount = 1980.40m };
        matcher.MatchDeterministic(new[] { payout, transfer, later }, data, new BankMatchingOptions());

        Assert.Equal(BankLineMatchStatus.Ignored, payout.MatchStatus);
        Assert.NotEqual(BankLineMatchStatus.Ignored, transfer.MatchStatus);
        Assert.NotEqual(BankLineMatchStatus.Ignored, later.MatchStatus);
    }

    [Fact]
    public void StripeAndShopifyPayouts_EachClaimTheirOwnDeposit()
    {
        var data = CompanyWithPayout();
        data.Settings.Integrations.Stripe.ImportedPayouts.Add(
            new StripePayoutRecord { StripePayoutId = "po_1", AmountCents = 198040, Currency = "CAD", Date = new DateTime(2027, 3, 18) });
        var first = new BankStatementLine { Id = "A", Date = new DateTime(2027, 3, 18), Description = "DEPOSIT", Amount = 1980.40m };
        var second = new BankStatementLine { Id = "B", Date = new DateTime(2027, 3, 19), Description = "DEPOSIT", Amount = 1980.40m };

        new BankMatchingService().MatchDeterministic(new[] { first, second }, data, new BankMatchingOptions());

        Assert.Equal(BankLineMatchStatus.Ignored, first.MatchStatus);
        Assert.Equal(BankLineMatchStatus.Ignored, second.MatchStatus);
        Assert.Equal("po_1", first.StripePayoutId);
        Assert.Equal(PayoutId, second.ShopifyPayoutId);
    }
}
