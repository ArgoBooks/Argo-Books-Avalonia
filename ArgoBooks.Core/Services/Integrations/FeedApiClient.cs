using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>The provider keys argorobots.com knows the connections by.</summary>
public static class FeedProviders
{
    public const string Square = "square";
    public const string Wise = "wise";
    public const string Qonto = "qonto";
}

/// <summary>A sign-in started on argorobots.com: the provider page to open and the token to ask how it went.</summary>
public sealed record FeedConnectStart(
    [property: JsonPropertyName("authorize_url")] string AuthorizeUrl,
    [property: JsonPropertyName("poll_token")] string PollToken,
    [property: JsonPropertyName("expires_in")] int ExpiresIn);

/// <summary>How a sign-in stands: pending, connected, denied, cancelled or expired, with the connection token once.</summary>
public sealed record FeedConnectStatus(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("connection_token")] string? ConnectionToken);

/// <summary>An answer from argorobots.com that is not a success, with the code and, for an ended connection, the reason.</summary>
public class FeedApiException(string code, string message, HttpStatusCode? status = null, TimeSpan? retryAfter = null, string? reason = null)
    : Exception(message)
{
    public string Code { get; } = code;

    public HttpStatusCode? Status { get; } = status;

    public TimeSpan? RetryAfter { get; } = retryAfter;

    /// <summary>With CONNECTION_ENDED: revoked, expired or disconnected.</summary>
    public string? Reason { get; } = reason;

    public bool ConnectionEnded => Code == "CONNECTION_ENDED" || Code == "INVALID_CONNECTION";

    /// <summary>argorobots.com has no app credentials for the provider yet, or the provider is not offered.</summary>
    public bool NotAvailable => Code is "PROVIDER_NOT_CONFIGURED" or "PROVIDER_NOT_AVAILABLE" or "NOT_FOUND";
}

/// <summary>
/// Client for the feed endpoints on argorobots.com, which hold the Square and Qonto tokens and pass reads through.
/// The app holds only the connection token argorobots.com hands over once the business allows access.
/// </summary>
public class FeedApiClient(HttpClient http, Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    private static string Base => $"{ApiConfig.BaseUrl}/api/feeds";

    /// <summary>How many times a read is tried when the provider or argorobots.com asks to slow down.</summary>
    public const int MaxAttempts = 5;

    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;

    /// <summary>Starts a sign-in with the provider and returns the page to open in the browser.</summary>
    public async Task<FeedConnectStart> ConnectAsync(string provider, string? deviceId, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{Base}/connect.php");
        if (!string.IsNullOrEmpty(deviceId))
            req.Headers.TryAddWithoutValidation("X-Device-Id", deviceId);
        req.Content = Json(new { provider });
        return await SendAsync<FeedConnectStart>(req, ct);
    }

    public async Task<FeedConnectStatus> StatusAsync(string pollToken, CancellationToken ct = default)
    {
        using var req = Authorized(HttpMethod.Post, "/status.php", pollToken);
        return await SendAsync<FeedConnectStatus>(req, ct);
    }

    public async Task CancelAsync(string pollToken, CancellationToken ct = default)
    {
        using var req = Authorized(HttpMethod.Post, "/cancel.php", pollToken);
        await SendAsync<JsonElement>(req, ct);
    }

    /// <summary>Ends the connection: argorobots.com revokes it at the provider and forgets its tokens.</summary>
    public async Task DisconnectAsync(string connectionToken, CancellationToken ct = default)
    {
        using var req = Authorized(HttpMethod.Post, "/disconnect.php", connectionToken);
        await SendAsync<JsonElement>(req, ct);
    }

    /// <summary>Runs one read at the provider and returns the provider's answer as it sent it, waiting and trying again when asked to slow down.</summary>
    public async Task<JsonElement> ReadAsync(string connectionToken, string op, object? parameters = null, CancellationToken ct = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            using var req = Authorized(HttpMethod.Post, "/read.php", connectionToken);
            req.Content = Json(new { op, @params = parameters ?? new { } });
            try
            {
                var answer = await SendAsync<ReadAnswer>(req, ct);
                return answer.Data;
            }
            // Only the provider's limit is waited out; argorobots.com's own limit and a wait past a minute end the read with the site's message.
            catch (FeedApiException ex) when (ex.Code == "PROVIDER_RATE_LIMITED" && attempt < MaxAttempts && !(ex.RetryAfter > MaxWait))
            {
                await _delay(Backoff(attempt, ex.RetryAfter), ct);
            }
        }
    }

    /// <summary>The longest a read waits before trying again.</summary>
    public static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(60);

    /// <summary>Exponential backoff with jitter: about 1, 2, 4 and 8 seconds, or the wait the answer asked for when longer, never past <see cref="MaxWait"/>.</summary>
    public static TimeSpan Backoff(int attempt, TimeSpan? retryAfter, Random? random = null)
    {
        var baseMs = 1000 * Math.Pow(2, attempt - 1);
        var jitter = (random ?? Random.Shared).NextDouble() * baseMs * 0.5;
        var wait = TimeSpan.FromMilliseconds(baseMs + jitter);
        if (retryAfter is { } asked && asked > wait)
            wait = asked;
        return wait > MaxWait ? MaxWait : wait;
    }

    private sealed record ReadAnswer([property: JsonPropertyName("data")] JsonElement Data);

    private sealed record ErrorAnswer(
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("errorCode")] string? ErrorCode,
        [property: JsonPropertyName("reason")] string? Reason);

    private static HttpRequestMessage Authorized(HttpMethod method, string path, string token)
    {
        var req = new HttpRequestMessage(method, Base + path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return req;
    }

    private static StringContent Json<T>(T body) =>
        new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    private async Task<T> SendAsync<T>(HttpRequestMessage req, CancellationToken ct)
    {
        using var resp = await http.SendAsync(req, ct);
        var json = await resp.Content.ReadAsStringAsync(ct);

        if (!resp.IsSuccessStatusCode)
        {
            var error = TryRead<ErrorAnswer>(json);
            var status = (int)resp.StatusCode;
            throw new FeedApiException(
                string.IsNullOrEmpty(error?.ErrorCode) ? $"http_{status}" : error.ErrorCode,
                string.IsNullOrEmpty(error?.Message) ? $"argorobots.com returned HTTP {status}." : error.Message,
                resp.StatusCode,
                resp.Headers.RetryAfter?.Delta,
                error?.Reason);
        }

        var answer = TryRead<T>(json);
        return answer ?? throw new FeedApiException("INVALID_RESPONSE", "argorobots.com sent an answer that could not be read.", resp.StatusCode);
    }

    private static T? TryRead<T>(string json)
    {
        try
        {
            return string.IsNullOrWhiteSpace(json) ? default : JsonSerializer.Deserialize<T>(json);
        }
        catch (JsonException)
        {
            return default;
        }
    }
}
