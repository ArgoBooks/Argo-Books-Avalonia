using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Gulf;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Localization;

namespace ArgoBooks.Services;

/// <summary>What a connected Salla store has waiting, read through Argo's server, which holds the store's Salla token.</summary>
public static class SallaSync
{
    /// <summary>Stands in for argorobots.com when set, for the screens tool and tests.</summary>
    internal static Func<CompanyData, Task<SallaPendingPage?>>? Reader { get; set; }

    /// <summary>True for a Saudi company whose store is paired, while Salla is released.</summary>
    public static bool IsConnected(CompanyData? data) =>
        data != null && SaudiRelease.IsOn(data) && data.Settings.Integrations.SallaIfUsed is { Connected: true, ConnectionToken.Length: > 0 };

    public static SallaSyncService Service(HttpClient http) => new(new SallaApiClient(http));

    /// <summary>Every order and refund the store has waiting, or null when the company has no Salla connection.</summary>
    public static async Task<SallaPendingPage?> PendingAsync(CompanyData? data, HttpClient? http)
    {
        if (!IsConnected(data))
            return null;
        if (Reader is { } reader)
            return await reader(data!);
        return http == null ? null : await Service(http).PreviewAsync(data!);
    }

    /// <summary>How many orders and refunds wait, which the server answers without reading them from Salla.</summary>
    public static async Task<SallaCounts?> CountsAsync(CompanyData? data, HttpClient? http)
    {
        if (!IsConnected(data))
            return null;
        if (Reader is { } reader)
            return await reader(data!) is { } page ? new SallaCounts(page.Orders.Count, page.Refunds.Count) : null;
        return http == null ? null : await new SallaApiClient(http).CountsAsync(data!.Settings.Integrations.Salla.ConnectionToken!);
    }

    /// <summary>The EndedReason a refusal stores, or null when the refusal leaves the connection standing.</summary>
    public static string? ReasonFor(string? code) => code switch
    {
        "STORE_UNINSTALLED" => "uninstalled",
        "CONNECTION_REPLACED" => "replaced",
        "DISCONNECTED" => "disconnected",
        "INVALID_CONNECTION" => "ended",
        _ => null
    };

    /// <summary>What Settings shows for an ended connection, or null while there is nothing to say.</summary>
    public static string? EndedText(string? reason) => reason switch
    {
        "uninstalled" => "Argo Books was removed from your Salla store, so the connection ended.".Translate(),
        "replaced" => "This Salla store is now connected to another company.".Translate(),
        "ended" => "Your Salla connection has ended. Type a new code from the Argo Books app in Salla to reconnect.".Translate(),
        _ => null
    };

    /// <summary>Forgets the company's Salla connection, keeping the store's name and what was imported.</summary>
    public static void Disconnect(CompanyData data, string reason)
    {
        var salla = data.Settings.Integrations.Salla;
        salla.Connected = false;
        salla.ConnectionToken = null;
        salla.EndedReason = reason;
        data.MarkAsModified();
    }

    /// <summary>Ends the connection when the exception is a refusal that ends it, and returns the text to show; null leaves it alone.</summary>
    public static string? TryEnd(CompanyData data, Exception ex)
    {
        if (ex is not SallaApiException refusal || ReasonFor(refusal.Code) is not { } reason)
            return null;
        Disconnect(data, reason);
        return EndedText(reason) ?? "Disconnected from Salla.".Translate();
    }

    public static string SubtitleFor(SallaIntegrationSettings salla) => salla.LastSyncTime is { } last
        ? "Since your last sync on {0}. Nothing is saved until you choose Import.".TranslateFormat(DateFormatService.Format(last))
        : "Nothing is saved until you choose Import.".Translate();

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
