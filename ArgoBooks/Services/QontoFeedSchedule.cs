using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;

namespace ArgoBooks.Services;

/// <summary>
/// The Qonto sync, run every hour, from Sync now and when Bank Matching opens: new lines go into each account's Bank
/// Matching session and are matched, and matched expenses get the receipts added in Qonto.
/// </summary>
public static class QontoFeedSchedule
{
    /// <summary>How soon after a sync opening Bank Matching asks Qonto again.</summary>
    public static readonly TimeSpan OpenInterval = TimeSpan.FromMinutes(5);

    private static readonly SemaphoreSlim Running = new(1, 1);
    private static DateTime _lastOpenSync = DateTime.MinValue;

    internal static Func<DateTime> Clock { get; set; } = () => DateTime.Now;

    internal static Func<FeedApiClient?> ApiFactory { get; set; } = () => App.SharedHttpClient is { } http ? new FeedApiClient(http) : null;

    /// <summary>Downloads the receipt files from the links Qonto gives.</summary>
    internal static Func<HttpClient?> Files { get; set; } = () => App.SharedHttpClient;

    /// <summary>One sync, then the file saved the way integration changes are, and Bank Matching reloaded when it is on screen.</summary>
    public static async Task RunAsync(CompanyData data, FeedApiClient api)
    {
        var manager = App.CompanyManager;
        if (!FeedsRelease.Ready || manager == null || manager.IsSampleCompany || manager.CompanyData != data
            || !data.Settings.Integrations.Qonto.Connected)
            return;

        await Running.WaitAsync();
        try
        {
            if (manager.CompanyData != data || !data.Settings.Integrations.Qonto.Connected)
                return;

            await manager.EnsureReceiptsLoadedAsync();
            var outcome = await new QontoFeedSync(api, Files()).SyncAsync(data, Clock());
            if (outcome == null || manager.CompanyData != data)
                return;
            if (outcome is { Error: { } error, Record.Outcome: "failed" })
                App.ErrorLogger?.LogError(error, ErrorCategory.Network, "Qonto sync");

            data.MarkAsModified();
            await App.SaveSettingChangeAsync("a Qonto sync");
            if (outcome.BooksChanged)
            {
                // The new lines are not in the settings that were just saved, so closing still asks to save them.
                manager.MarkChangedWithoutUndo();
                App.ReloadBankMatchingIfOpen();
            }
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.Network, "Qonto sync");
        }
        finally
        {
            Running.Release();
        }
    }

    /// <summary>Opening Bank Matching asks Qonto for what is new, at most once every few minutes.</summary>
    public static async Task SyncOnOpenAsync()
    {
        var data = App.CompanyManager?.CompanyData;
        if (!FeedsRelease.Ready || data?.Settings.Integrations.Qonto is not { Connected: true } feed || Running.CurrentCount == 0)
            return;

        var now = Clock();
        var last = feed.LastSyncTime is { } synced && synced > _lastOpenSync ? synced : _lastOpenSync;
        if (now - last < OpenInterval || ApiFactory() is not { } api)
            return;

        _lastOpenSync = now;
        await RunAsync(data, api);
    }

    /// <summary>Brings in the receipts Qonto holds for a line just matched or recorded as an expense in Bank Matching.</summary>
    public static async Task AttachReceiptsAsync(BankStatementLine line, AttachedReceipts? attached = null)
    {
        var manager = App.CompanyManager;
        var data = manager?.CompanyData;
        if (!FeedsRelease.Ready || manager == null || data == null || manager.IsSampleCompany
            || data.Settings.Integrations.Qonto is not { Connected: true, AttachReceipts: true } feed
            || line.Attachments is not { Count: > 0 } || ApiFactory() is not { } api)
            return;

        try
        {
            await manager.EnsureReceiptsLoadedAsync();
            var added = await new QontoFeedSync(api, Files()).AttachReceiptsAsync(data, line, attached);
            if (added > 0 && manager.CompanyData == data)
                manager.MarkAsChanged();
        }
        catch (FeedApiException ex) when (ex.ConnectionEnded)
        {
            if (FeedConnectionEnd.TryEnd(feed, ex, Clock()) != null && manager.CompanyData == data)
            {
                data.MarkAsModified();
                await App.SaveSettingChangeAsync("the ended Qonto connection");
            }
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.Network, "Bringing in receipts from Qonto");
        }
    }
}
