using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Localization;

namespace ArgoBooks.Services;

/// <summary>What a connected Salla store has waiting, read through Argo's server, which holds the store's Salla token.</summary>
public static class SallaSync
{
    /// <summary>Reads the store's waiting orders and refunds; empty until the server's Salla endpoints exist.</summary>
    internal static Func<CompanyData, Task<SallaPendingPage?>>? Reader { get; set; }

    public static async Task<SallaPendingPage?> PendingAsync(CompanyData? data) =>
        data?.Settings.Integrations.Salla is { Connected: true } && Reader is { } reader ? await reader(data) : null;

    /// <summary>"12 new Salla orders and 1 refund are ready to bring in.", or empty when nothing waits.</summary>
    public static string BannerText(int orders, int refunds)
    {
        var first = orders > 0
            ? orders == 1 ? "1 new Salla order".Translate() : "{0} new Salla orders".TranslateFormat(orders)
            : refunds == 1 ? "1 Salla refund".Translate() : "{0} Salla refunds".TranslateFormat(refunds);
        if (orders + refunds == 0)
            return string.Empty;
        if (orders == 0 || refunds == 0)
            return orders + refunds == 1 ? "{0} is ready to bring in.".TranslateFormat(first) : "{0} are ready to bring in.".TranslateFormat(first);
        var second = refunds == 1 ? "1 refund".Translate() : "{0} refunds".TranslateFormat(refunds);
        return "{0} are ready to bring in.".TranslateFormat("{0} and {1}".TranslateFormat(first, second));
    }

    /// <summary>The lines of the preview: the orders and their VAT, refunds, the Salla Payments fees and what the payouts carry, in SAR.</summary>
    public static IReadOnlyList<ShopifyPreviewRow> Rows(SallaSyncPreview preview)
    {
        const string minus = "\u2212";
        string Sar(decimal amount) => CurrencyInfo.FormatAmount(amount, "SAR");
        var rows = new List<ShopifyPreviewRow>();
        var orders = preview.Orders.Count;
        if (orders > 0)
        {
            rows.Add(new ShopifyPreviewRow(orders == 1 ? "1 order → Revenue".Translate() : "{0} orders → Revenue".TranslateFormat(orders), Sar(preview.Sales), false));
            rows.Add(new ShopifyPreviewRow(orders == 1 ? "{0}, on 1 order".TranslateFormat("VAT 15%".Translate()) : "{0}, on {1} orders".TranslateFormat("VAT 15%".Translate(), orders), Sar(preview.Vat), true));
        }
        var refunds = preview.Refunds.Count;
        if (refunds > 0)
            rows.Add(new ShopifyPreviewRow(refunds == 1 ? "1 refund → linked to its order".Translate() : "{0} refunds → linked to their orders".TranslateFormat(refunds),
                minus + Sar(preview.Refunded), false));
        if (preview.Fees > 0)
        {
            rows.Add(new ShopifyPreviewRow("Salla Payments fees → Expenses".Translate(), Sar(preview.Fees), false));
            rows.Add(new ShopifyPreviewRow("VAT on the fees, which you can claim back".Translate(), Sar(preview.FeesVat), true));
        }
        var online = preview.Orders.Count(o => SallaFees.PaidOutBySalla(o.PaymentMethod));
        if (online > 0)
            rows.Add(new ShopifyPreviewRow(online == 1
                    ? "1 order paid online → Salla balance, matched to its payout in Banking".Translate()
                    : "{0} orders paid online → Salla balance, matched to their payouts in Banking".TranslateFormat(online),
                Sar(preview.ToBePaidOut), false));

        rows.Add(new ShopifyPreviewRow("Salla issued and reported the ZATCA invoice for each order, so Argo keeps Salla's invoice number and doesn't report them again.".Translate(), string.Empty, false));
        rows.Add(new ShopifyPreviewRow("Salla doesn't share its fees, so Argo works them out from Salla's published rates. Check them against your Salla Payments statement.".Translate(), string.Empty, false));
        if (preview.PaidElsewhere > 0)
            rows.Add(new ShopifyPreviewRow(preview.PaidElsewhere == 1
                ? "Tabby or Tamara pays you directly for 1 order, with no Salla fee.".Translate()
                : "Tabby or Tamara pays you directly for {0} orders, with no Salla fee.".TranslateFormat(preview.PaidElsewhere), string.Empty, false));
        if (preview.PaidOnDelivery > 0)
            rows.Add(new ShopifyPreviewRow(preview.PaidOnDelivery == 1
                ? "1 order paid by cash on delivery or bank transfer reaches you outside Salla Payments, with no Salla fee.".Translate()
                : "{0} orders paid by cash on delivery or bank transfer reach you outside Salla Payments, with no Salla fee.".TranslateFormat(preview.PaidOnDelivery), string.Empty, false));
        return rows;
    }
}
