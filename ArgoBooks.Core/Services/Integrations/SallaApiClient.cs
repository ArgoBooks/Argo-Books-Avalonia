using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>argorobots.com refused a Salla call, with its error code such as INVALID_CODE or DISCONNECTED.</summary>
public sealed class SallaApiException(string code, string message, HttpStatusCode? status = null) : Exception(message)
{
    public string Code { get; } = code;
    public HttpStatusCode? Status { get; } = status;

    /// <summary>True when the server says this computer's connection to the store is over.</summary>
    public bool ConnectionEnded => Code is "STORE_UNINSTALLED" or "CONNECTION_REPLACED" or "DISCONNECTED" or "INVALID_CONNECTION";
}

/// <summary>What pairing a code gave: the connection token and the store behind it.</summary>
public sealed record SallaPairResult(
    [property: JsonPropertyName("connection_token")] string ConnectionToken,
    [property: JsonPropertyName("store_id")] string StoreId,
    [property: JsonPropertyName("store_name")] string? StoreName,
    [property: JsonPropertyName("store_domain")] string? StoreDomain,
    [property: JsonPropertyName("import_from")] string? ImportFrom);

/// <summary>Client for the Salla endpoints on argorobots.com, which holds the store's Salla tokens and reads Salla's Merchant API for the desktop.</summary>
public class SallaApiClient(HttpClient http)
{
    private static string Base => $"{ApiConfig.BaseUrl}/api/salla";

    /// <summary>The most orders the server reads from Salla for one page, which keeps a page inside Salla's rate limit.</summary>
    public const int PageSize = 10;

    public async Task<SallaPairResult> ClaimCodeAsync(string code, string companyUid, string companyLabel, string deviceId, string? licenseKey,
        CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{Base}/pair-claim.php");
        req.Headers.TryAddWithoutValidation("X-Device-Id", deviceId);
        if (!string.IsNullOrEmpty(licenseKey))
            req.Headers.TryAddWithoutValidation("X-License-Key", licenseKey);
        req.Content = Json(new { code = ShopifyApiClient.NormalizeCode(code), company_uid = companyUid, company_label = companyLabel, app_version = AppInfo.VersionNumber });
        var answer = await SendAsync<SallaPairResult>(req, ct);
        return string.IsNullOrEmpty(answer.ConnectionToken)
            ? throw new SallaApiException("INVALID_RESPONSE", "The server did not return a connection.")
            : answer;
    }

    /// <summary>How many orders and refunds wait, without reading them from Salla.</summary>
    public async Task<SallaCounts> CountsAsync(string token, CancellationToken ct = default)
    {
        using var req = Authorized(HttpMethod.Get, "/pending.php?count_only=1", token);
        return (await SendAsync<SallaPendingPage>(req, ct)).Counts ?? new SallaCounts(0, 0);
    }

    /// <summary>One page of orders and refunds; pass null for the first page and then each page's next cursor.</summary>
    public async Task<SallaPendingPage> PageAsync(string token, string? cursor, CancellationToken ct = default)
    {
        using var req = Authorized(HttpMethod.Get, $"/pending.php?cursor={Uri.EscapeDataString(cursor ?? "")}&limit={PageSize}", token);
        return await SendAsync<SallaPendingPage>(req, ct);
    }

    /// <summary>Marks what the books took in as imported, as one batch, and returns its id; a repeated key returns the same batch.</summary>
    public async Task<string> ClaimAsync(string token, IReadOnlyList<string> orderIds, IReadOnlyList<string> refundIds, string idempotencyKey,
        CancellationToken ct = default)
    {
        using var req = Authorized(HttpMethod.Post, "/claim.php", token);
        req.Content = Json(new { order_ids = orderIds, refund_ids = refundIds, idempotency_key = idempotencyKey });
        var answer = await SendAsync<ClaimAnswer>(req, ct);
        return string.IsNullOrEmpty(answer.BatchId) ? throw new SallaApiException("INVALID_RESPONSE", "The server did not return an import batch.") : answer.BatchId;
    }

    public async Task ReleaseAsync(string token, string batchId, CancellationToken ct = default)
    {
        using var req = Authorized(HttpMethod.Post, "/release.php", token);
        req.Content = Json(new { batch_id = batchId });
        await SendAsync<JsonElement>(req, ct);
    }

    /// <summary>Hands back the batch a claim under this key made, for a claim whose answer never arrived; NOT_FOUND means it never landed.</summary>
    public async Task ReleaseClaimAsync(string token, string idempotencyKey, CancellationToken ct = default)
    {
        using var req = Authorized(HttpMethod.Post, "/release.php", token);
        req.Content = Json(new { idempotency_key = idempotencyKey });
        await SendAsync<JsonElement>(req, ct);
    }

    public async Task DisconnectAsync(string token, CancellationToken ct = default)
    {
        using var req = Authorized(HttpMethod.Post, "/disconnect.php", token);
        await SendAsync<JsonElement>(req, ct);
    }

    private sealed record ClaimAnswer([property: JsonPropertyName("batch_id")] string? BatchId);

    private sealed record ErrorAnswer(
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("errorCode")] string? ErrorCode);

    private static HttpRequestMessage Authorized(HttpMethod method, string path, string token)
    {
        var req = new HttpRequestMessage(method, Base + path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return req;
    }

    private static StringContent Json<T>(T body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    private async Task<T> SendAsync<T>(HttpRequestMessage req, CancellationToken ct)
    {
        using var resp = await http.SendAsync(req, ct);
        var json = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            var error = TryRead<ErrorAnswer>(json);
            var status = (int)resp.StatusCode;
            throw new SallaApiException(
                string.IsNullOrEmpty(error?.ErrorCode) ? $"http_{status}" : error.ErrorCode,
                string.IsNullOrEmpty(error?.Message) ? $"argorobots.com returned HTTP {status}." : error.Message,
                resp.StatusCode);
        }
        return TryRead<T>(json) ?? throw new SallaApiException("INVALID_RESPONSE", "argorobots.com sent an answer that could not be read.", resp.StatusCode);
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
