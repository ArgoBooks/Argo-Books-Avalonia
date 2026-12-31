using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Services;

/// <summary>Where a friend who came through the link has got to.</summary>
public enum ReferFriendState
{
    FreeMonth,
    Paying,
    MonthEarned,
    NotPaying,
    NoMonth
}

/// <summary>What the free months a person has earned are doing now.</summary>
public enum ReferMonthsState
{
    None,
    Moved,
    PremiumOn,
    Saved
}

/// <summary>Refer a friend: this copy's link, the friends who joined through it and the free months they earned, all kept by the website.</summary>
public static class ReferFriendService
{
    public const string Endpoint = "/api/refer/status.php";

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>Asks the website for this copy's link and friends, which also makes the link the first time and switches on any free months that are waiting. Returns null when it could not be reached.</summary>
    public static async Task<ReferStatus?> FetchAsync(HttpClient httpClient, string? deviceId, string? licenseKey, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(deviceId))
            return null;

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{ApiConfig.BaseUrl}{Endpoint}");
        LicenseAuthHelper.AddAuthHeaders(request, licenseKey, deviceId);

        using var response = await httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
            return null;

        return Parse(await response.Content.ReadAsStringAsync(cancellationToken));
    }

    /// <summary>The website's answer, or null when it is not a successful one.</summary>
    public static ReferStatus? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            var status = JsonSerializer.Deserialize<ReferStatus>(json, JsonOptions);
            return status is { Success: true } && !string.IsNullOrEmpty(status.Link) ? status : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>A date the website writes as year-month-day, or null.</summary>
    public static DateTime? ParseDate(string? value) =>
        DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    public static ReferFriendState StateOf(string? status) => status switch
    {
        "paying" => ReferFriendState.Paying,
        "month_earned" => ReferFriendState.MonthEarned,
        "not_paying" => ReferFriendState.NotPaying,
        "no_month" => ReferFriendState.NoMonth,
        _ => ReferFriendState.FreeMonth
    };

    public static ReferMonthsState MonthsStateOf(ReferMonths? months) => months?.State switch
    {
        "moved" => ReferMonthsState.Moved,
        "premium_on" => ReferMonthsState.PremiumOn,
        "saved" => ReferMonthsState.Saved,
        _ => ReferMonthsState.None
    };

    /// <summary>A fingerprint of a licence key, so the app can recognise the key its free months gave it without keeping a second copy of the key.</summary>
    public static string KeyFingerprint(string key) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.Trim()))).ToLowerInvariant();

    /// <summary>Whether <paramref name="key"/> is the one whose fingerprint was kept when free months switched Premium on.</summary>
    public static bool IsFreeMonthsKey(string? key, string? keptFingerprint) =>
        !string.IsNullOrWhiteSpace(key) && !string.IsNullOrEmpty(keptFingerprint)
        && string.Equals(KeyFingerprint(key), keptFingerprint, StringComparison.OrdinalIgnoreCase);
}

/// <summary>The website's answer about this copy's link.</summary>
public sealed class ReferStatus
{
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    /// <summary>The link as people read it, such as argorobots.com/f/k7q2mx.</summary>
    [JsonPropertyName("link")]
    public string Link { get; set; } = string.Empty;

    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    [JsonPropertyName("terms_url")]
    public string TermsUrl { get; set; } = string.Empty;

    [JsonPropertyName("joined")]
    public int Joined { get; set; }

    [JsonPropertyName("paying")]
    public int Paying { get; set; }

    [JsonPropertyName("months_earned")]
    public int MonthsEarned { get; set; }

    [JsonPropertyName("months")]
    public ReferMonths? Months { get; set; }

    [JsonPropertyName("friends")]
    public List<ReferFriend> Friends { get; set; } = [];

    /// <summary>Set only when this copy has no licence and its free months are running, so the app can switch Premium on with it.</summary>
    [JsonPropertyName("license_key")]
    public string? LicenseKey { get; set; }

    [JsonPropertyName("plan")]
    public string? Plan { get; set; }
}

public sealed class ReferMonths
{
    [JsonPropertyName("state")]
    public string? State { get; set; }

    [JsonPropertyName("count")]
    public int Count { get; set; }

    [JsonPropertyName("moved_from")]
    public string? MovedFrom { get; set; }

    [JsonPropertyName("moved_to")]
    public string? MovedTo { get; set; }

    [JsonPropertyName("premium_until")]
    public string? PremiumUntil { get; set; }
}

/// <summary>One friend, shown only by the day they joined and how far they have got, never by name.</summary>
public sealed class ReferFriend
{
    [JsonPropertyName("joined")]
    public string? Joined { get; set; }

    [JsonPropertyName("status")]
    public string? Status { get; set; }

    [JsonPropertyName("free_month_until")]
    public string? FreeMonthUntil { get; set; }

    [JsonPropertyName("paying_since")]
    public string? PayingSince { get; set; }

    [JsonPropertyName("month_on")]
    public string? MonthOn { get; set; }
}
