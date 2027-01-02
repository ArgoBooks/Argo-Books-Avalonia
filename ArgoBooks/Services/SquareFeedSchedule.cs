using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Localization;
using ArgoBooks.ViewModels;

namespace ArgoBooks.Services;

/// <summary>The hourly Square check: reads what is new and offers it with the banner on the Revenue page.</summary>
public static class SquareFeedSchedule
{
    /// <summary>How long a check's preview is reused, so Review opens at once without Square having moved on much.</summary>
    private static readonly TimeSpan KeepFor = TimeSpan.FromMinutes(10);

    private static SquareSyncPreview? _kept;
    private static CompanyData? _keptFor;
    private static DateTime _keptAt;
    private static bool _running;

    public static async Task RunAsync(CompanyData data, FeedApiClient api)
    {
        if (await CheckAsync(data, api) is { } preview)
            App.ShowSquareBanner(preview.Days.Count, preview.Payouts.Count);
    }

    /// <summary>Shows the banner from the last check when it is recent, and checks again when it is not.</summary>
    public static async Task RefreshBannerAsync()
    {
        var data = App.CompanyManager?.CompanyData;
        if (!FeedsRelease.Ready || data == null || !data.Settings.Integrations.Square.Connected)
        {
            App.ShowSquareBanner(0, 0);
            return;
        }
        if (CheckedLately(data))
        {
            App.ShowSquareBanner(_kept?.Days.Count ?? 0, _kept?.Payouts.Count ?? 0);
            return;
        }
        if (App.CompanyManager?.IsSampleCompany != true && App.SharedHttpClient is { } http)
            await RunAsync(data, new FeedApiClient(http));
    }

    /// <summary>The preview of the last check while it is recent and for the open company, or null.</summary>
    public static SquareSyncPreview? Kept(CompanyData data) => CheckedLately(data) ? _kept : null;

    private static bool CheckedLately(CompanyData data) => _keptFor == data && DateTime.Now - _keptAt < KeepFor;

    /// <summary>Drops the kept preview and hides the banner, as after an import.</summary>
    public static void Forget()
    {
        _kept = null;
        _keptFor = null;
        App.ShowSquareBanner(0, 0);
    }

    /// <summary>Checks Square in the background; a failure is recorded once in the status list and leaves the banner as it was.</summary>
    private static async Task<SquareSyncPreview?> CheckAsync(CompanyData data, FeedApiClient api)
    {
        var square = data.Settings.Integrations.Square;
        if (!FeedsRelease.Ready || _running || !square.Connected)
            return null;

        _running = true;
        try
        {
            var preview = await new SquareFeedSync(api).CheckAsync(data, DateTimeOffset.Now);
            if (App.CompanyManager?.CompanyData != data)
                return null;
            if (preview.TaxesAdded > 0)
            {
                data.MarkAsModified();
                await App.SaveSettingChangeAsync("an integration change");
            }

            preview = preview.WithoutFiledPeriods(data, out _);
            _kept = preview.HasActivity ? preview : null;
            _keptFor = data;
            _keptAt = DateTime.Now;
            return preview;
        }
        catch (Exception ex) when (ex is FeedApiException or HttpRequestException or TaskCanceledException)
        {
            if (App.CompanyManager?.CompanyData != data)
                return null;

            var reason = FeedConnectionEnd.TryEnd(square, ex, DateTime.Now);
            if (reason != null)
            {
                _kept = null;
                App.ShowSquareBanner(0, 0);
                if (reason != "disconnected")
                    App.AddNotification("Square".Translate(), IntegrationImportFlow.SquareEndedText(reason), NotificationType.Warning);
            }
            else if (square.SyncHistory.LastOrDefault()?.Outcome != "failed")
            {
                // An hourly check that keeps failing is one entry in the list, not one an hour.
                SquareFeedSync.Record(square, DateTime.Now, "failed");
            }
            else
            {
                return null;
            }

            data.MarkAsModified();
            await App.SaveSettingChangeAsync("an integration change");
            // The tab turns amber at once when Square stops sharing; a failed check waits for the tab's next load, so edits there are kept.
            if (reason != null)
                App.SettingsModalViewModel?.SquareFeed.Refresh(data, DateTime.Now);
            App.ErrorLogger?.LogWarning("Square check failed", "Scheduled Square sync", ErrorCategory.Network, ex.Message);
            return null;
        }
        finally
        {
            _running = false;
        }
    }
}
