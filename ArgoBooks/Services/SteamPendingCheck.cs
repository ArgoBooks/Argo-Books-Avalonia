using System.Net;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Integrations;

namespace ArgoBooks.Services;

/// <summary>Counts the Steam days waiting for the Revenue page's banner, and stops asking with a key Steam refused until the user connects or syncs again.</summary>
public static class SteamPendingCheck
{
    // Steam rate limits an address that keeps sending a refused key, and the banner check runs on every visit to the page.
    private static string? _refusedKey;

    /// <summary>How many changed days wait, or null when Steam is not connected, the key was refused, or Steam can't be reached.</summary>
    public static async Task<int?> CountAsync(CompanyData? data, HttpClient? http)
    {
        var steam = data?.Settings.Integrations.Steam;
        if (data == null || steam is not { Connected: true } || string.IsNullOrWhiteSpace(steam.ApiKey) || http == null)
            return null;

        var key = steam.ApiKey.Trim();
        if (key == _refusedKey)
            return null;

        try
        {
            return await new SteamSyncService(new SteamApiClient(http)).CountWaitingDaysAsync(data);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.Forbidden)
        {
            _refusedKey = key;
            return null;
        }
        catch
        {
            // Steam being unreachable is not worth an error on a page about something else; a sync or Settings reports it.
            return null;
        }
    }

    /// <summary>Remembers that Steam refused the company's key, so the banner check stops sending it.</summary>
    public static void Refused(CompanyData data) => _refusedKey = data.Settings.Integrations.Steam.ApiKey?.Trim();

    /// <summary>Lets the banner check ask Steam again, after the user connects or syncs.</summary>
    public static void Resume() => _refusedKey = null;
}
