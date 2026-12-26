using System.Net.Http.Json;
using System.Text.Json.Serialization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Validation;
using ArgoBooks.Shared.Telemetry;

namespace ArgoBooks.Core.Services;

/// <summary>
/// Sends the address typed into the Create Company wizard to the website, which follows up with
/// tips for getting set up. Sent once, with no retry, and never stored in the app.
/// </summary>
public static class OnboardingEmailService
{
    private static readonly string SubscribeUrl = $"{ApiConfig.BaseUrl}/api/onboarding/subscribe.php";

    private sealed class SubscribeBody
    {
        [JsonPropertyName("email")]      public string Email { get; set; } = "";
        [JsonPropertyName("country")]    public string? Country { get; set; }
        [JsonPropertyName("language")]   public string? Language { get; set; }
        [JsonPropertyName("appVersion")] public string AppVersion { get; set; } = "";
        [JsonPropertyName("platform")]   public string Platform { get; set; } = "";
    }

    /// <summary>True when the address is worth sending: blank and malformed ones are not.</summary>
    public static bool ShouldSend(string? email) =>
        !string.IsNullOrWhiteSpace(email) && DataValidator.IsValidEmail(email);

    /// <summary>
    /// Posts the address. Returns true when the website accepted it. Never throws, because the
    /// company has already been created and nothing about it depends on this.
    /// </summary>
    public static async Task<bool> SendAsync(
        string? email,
        string? countryName,
        string? languageCode,
        IErrorLogger? errorLogger = null,
        HttpClient? httpClient = null)
    {
        if (!ShouldSend(email))
            return false;

        try
        {
            using var ownedClient = httpClient == null ? new HttpClient { Timeout = TimeSpan.FromSeconds(15) } : null;
            var http = httpClient ?? ownedClient!;

            var body = new SubscribeBody
            {
                Email = email!.Trim(),
                Country = Countries.Find(countryName)?.Code,
                Language = languageCode,
                AppVersion = AppInfo.VersionNumber,
                Platform = AiProxyClient.PlatformTag
            };

            using var response = await http.PostAsJsonAsync(SubscribeUrl, body);
            if (!response.IsSuccessStatusCode)
            {
                errorLogger?.LogWarning($"Onboarding email refused: {(int)response.StatusCode}",
                    "OnboardingEmail", ErrorCategory.Api, $"Http{(int)response.StatusCode}");
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            NetworkFailure.Report(errorLogger, ex, "Onboarding email send failed", ErrorCategory.Api);
            return false;
        }
    }
}
