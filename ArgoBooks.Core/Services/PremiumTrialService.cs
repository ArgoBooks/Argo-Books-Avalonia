using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Services;

/// <summary>The Premium trial a free computer gets once, timed by the website and kept in the settings so it works offline.</summary>
public static class PremiumTrialService
{
    public const string Endpoint = "/api/premium-trial.php";

    /// <summary>Whether a trial ending at <paramref name="endsUtc"/> is still running at <paramref name="nowUtc"/>.</summary>
    public static bool IsActive(DateTime? endsUtc, DateTime nowUtc) => endsUtc is { } ends && nowUtc < ends;

    /// <summary>Whether a trial ending at <paramref name="endsUtc"/> has run out by <paramref name="nowUtc"/>.</summary>
    public static bool HasEnded(DateTime? endsUtc, DateTime nowUtc) => endsUtc is { } ends && nowUtc >= ends;

    /// <summary>The time a trial is measured at: the computer's clock, but never earlier than <paramref name="latestUtc"/>, the latest time already measured.</summary>
    public static DateTime TrialNow(DateTime nowUtc, DateTime? latestUtc) =>
        latestUtc is { } latest && latest > nowUtc ? latest : nowUtc;

    /// <summary>Whole days left, counting a part day as one, so the last day reads "1 day left" rather than "0".</summary>
    public static int DaysLeft(DateTime? endsUtc, DateTime nowUtc) =>
        endsUtc is { } ends && nowUtc < ends ? (int)Math.Ceiling((ends - nowUtc).TotalDays) : 0;

    /// <summary>The end date an answer from the website gives, or null when this computer never had a trial.</summary>
    public static DateTime? EndsFrom(TrialStatus status, DateTime nowUtc) =>
        status.HasTrial ? nowUtc.AddSeconds(Math.Max(0, status.SecondsLeft)) : null;

    /// <summary>Asks the website for this computer's trial, which starts it the first time. Returns null when it could not be reached, so the caller keeps what it knew.</summary>
    public static async Task<TrialStatus?> FetchAsync(HttpClient httpClient, string? deviceId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(deviceId))
        {
            return null;
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{ApiConfig.BaseUrl}{Endpoint}");
        LicenseAuthHelper.AddAuthHeaders(request, licenseKey: null, deviceId);

        using var response = await httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var status = await response.Content.ReadFromJsonAsync<TrialStatus>(cancellationToken);
        return status is { Success: true } ? status : null;
    }

    /// <summary>The website's answer.</summary>
    public sealed class TrialStatus
    {
        [JsonPropertyName("success")]
        public bool Success { get; set; }

        [JsonPropertyName("has_trial")]
        public bool HasTrial { get; set; }

        [JsonPropertyName("seconds_left")]
        public long SecondsLeft { get; set; }
    }
}
