using ArgoBooks.Localization;

namespace ArgoBooks.Services;

/// <summary>What the Revenue page banner and its notification say the store has waiting.</summary>
public static class ShopifyBannerText
{
    /// <summary>"18 new Shopify orders, 2 refunds and 1 payout are ready to bring in.", naming Shopify on the first kind there is; empty when nothing waits.</summary>
    public static string For(int orders, int refunds, int payouts)
    {
        var parts = new List<string>();
        if (orders > 0)
            parts.Add(orders == 1 ? "1 new Shopify order".Translate() : "{0} new Shopify orders".TranslateFormat(orders));
        if (refunds > 0)
            parts.Add(parts.Count == 0
                ? refunds == 1 ? "1 Shopify refund".Translate() : "{0} Shopify refunds".TranslateFormat(refunds)
                : refunds == 1 ? "1 refund".Translate() : "{0} refunds".TranslateFormat(refunds));
        if (payouts > 0)
            parts.Add(parts.Count == 0
                ? payouts == 1 ? "1 Shopify payout".Translate() : "{0} Shopify payouts".TranslateFormat(payouts)
                : payouts == 1 ? "1 payout".Translate() : "{0} payouts".TranslateFormat(payouts));

        var list = parts.Count switch
        {
            0 => null,
            1 => parts[0],
            2 => "{0} and {1}".TranslateFormat(parts[0], parts[1]),
            _ => "{0}, {1} and {2}".TranslateFormat(parts[0], parts[1], parts[2])
        };
        if (list == null)
            return string.Empty;

        return orders + refunds + payouts == 1
            ? "{0} is ready to bring in.".TranslateFormat(list)
            : "{0} are ready to bring in.".TranslateFormat(list);
    }
}
