using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Localization;
using ArgoBooks.ViewModels;

namespace ArgoBooks.Services;

/// <summary>Tells the merchant when the store has orders, refunds or payouts waiting, once for each new count, checked when a company opens and on every visit to the Revenue page.</summary>
public static class ShopifyPendingNotice
{
    private static (string? Token, int Count) _lastTold;
    private static (string? Key, string? Plan) _lastAdopted;

    /// <summary>How many orders, refunds and payouts wait, or null when the company is not connected or the server can't be reached.</summary>
    /// <param name="notify">Shows the notice. Called only when the count is new for this connection.</param>
    public static async Task<int?> CheckAsync(CompanyData? data, HttpClient? http, Action? notify = null, ShopifyLicenseAdoption? adoption = null) =>
        await CheckCountsAsync(data, http, notify, adoption) is { } counts
            ? counts.Orders + counts.Refunds + counts.Payouts
            : null;

    /// <summary>What waits, kind by kind, or null when the company is not connected or the server can't be reached; a Premium key the plan carries is taken up.</summary>
    public static async Task<ShopifyCounts?> CheckCountsAsync(CompanyData? data, HttpClient? http, Action? notify = null, ShopifyLicenseAdoption? adoption = null)
    {
        var shopify = data?.Settings.Integrations.Shopify;
        if (shopify is not { Connected: true } || string.IsNullOrWhiteSpace(shopify.ConnectionToken) || http == null)
            return null;

        var token = shopify.ConnectionToken;
        ShopifyPendingCounts answer;
        try
        {
            answer = await new ShopifyApiClient(http).CountsAsync(token);
        }
        catch
        {
            // A store that can't be reached is not worth an error on a page about something else; a sync or Settings reports it.
            return null;
        }

        await AdoptAsync(answer.LicenseKey, answer.Plan, adoption);

        var counts = answer.Counts;
        int count = counts.Orders + counts.Refunds + counts.Payouts;
        if (count > 0 && _lastTold != (token, count))
            (notify ?? (() => NotifyUser(counts)))();
        _lastTold = (token, count);
        return counts;
    }

    /// <summary>Forgets what was last told, so the next check announces its count even if it is the same, as it is after an undo.</summary>
    public static void Forget() => _lastTold = default;

    private static async Task AdoptAsync(string? key, string? plan, ShopifyLicenseAdoption? adoption)
    {
        // Each key and plan is offered once a session, since a key bought elsewhere is checked online before it is kept.
        if (string.IsNullOrWhiteSpace(key) || _lastAdopted == (key, plan))
            return;

        try
        {
            await (adoption ?? ShopifyLicenseAdoption.ForApp()).AdoptAsync(key, plan);
            _lastAdopted = (key, plan);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.License, "Adopting the Shopify plan's licence failed");
        }
    }

    private static void NotifyUser(ShopifyCounts counts) =>
        App.AddNotification(
            "Shopify".Translate(),
            ShopifyBannerText.For(counts.Orders, counts.Refunds, counts.Payouts),
            NotificationType.Info,
            () => _ = App.OpenRevenueImportAsync(revenue => revenue.SyncShopifyFromBannerCommand));
}
