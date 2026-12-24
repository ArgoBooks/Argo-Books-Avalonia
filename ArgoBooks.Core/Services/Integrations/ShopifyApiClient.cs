using System.Net.Http.Headers;
using System.Text;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>Client for the Shopify endpoints on argorobots.com that a paired desktop calls.</summary>
public class ShopifyApiClient(HttpClient http)
{
    private static string Base => $"{ApiConfig.BaseUrl}/api/shopify";

    /// <summary>The most orders the server sends on one page.</summary>
    public const int PageSize = 50;

    /// <summary>Claims a pairing code, such as "k7q-4px", and returns the connection it starts.</summary>
    public async Task<ShopifyPairResult> ClaimCodeAsync(
        string code, string companyUid, string companyLabel, string deviceId, string? licenseKey, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{Base}/pair-claim.php");
        req.Headers.TryAddWithoutValidation("X-Device-Id", deviceId);
        if (!string.IsNullOrEmpty(licenseKey))
            req.Headers.TryAddWithoutValidation("X-License-Key", licenseKey);
        req.Content = Json(new
        {
            code = NormalizeCode(code),
            company_uid = companyUid,
            company_label = companyLabel,
            app_version = AppInfo.VersionNumber
        });

        return ShopifyPairResult.From(await SendAsync<ShopifyPairClaimResponse>(req, ct));
    }

    /// <summary>What can be brought in now, the plan, the Premium key and when this connection last imported.</summary>
    public async Task<ShopifyPendingCounts> CountsAsync(string token, CancellationToken ct = default)
    {
        using var req = Authorized(HttpMethod.Get, "/pending.php?count_only=1", token);
        return await SendAsync<ShopifyPendingCounts>(req, ct);
    }

    /// <summary>One page of orders to bring in; pass null for the first page and then each page's next cursor.</summary>
    public async Task<ShopifyPendingPage> PageAsync(string token, string? cursor, CancellationToken ct = default)
    {
        using var req = Authorized(HttpMethod.Get, $"/pending.php?cursor={Uri.EscapeDataString(cursor ?? "")}&limit={PageSize}", token);
        return await SendAsync<ShopifyPendingPage>(req, ct);
    }

    /// <summary>Marks what the books took in as imported, as one batch, and returns its id; a repeated key returns the same batch.</summary>
    public async Task<string> ClaimAsync(
        string token,
        IReadOnlyList<string> orderIds,
        IReadOnlyList<string> refundIds,
        IReadOnlyList<string> payoutIds,
        string idempotencyKey,
        CancellationToken ct = default)
    {
        using var req = Authorized(HttpMethod.Post, "/claim.php", token);
        req.Content = Json(new { order_ids = orderIds, refund_ids = refundIds, payout_ids = payoutIds, idempotency_key = idempotencyKey });
        var answer = await SendAsync<ClaimAnswer>(req, ct);
        return string.IsNullOrEmpty(answer.BatchId)
            ? throw new ShopifyApiException("INVALID_RESPONSE", "The server did not return an import batch.")
            : answer.BatchId;
    }

    /// <summary>Returns a batch to pending on the server, after the merchant undoes its import.</summary>
    public async Task ReleaseAsync(string token, string batchId, CancellationToken ct = default)
    {
        using var req = Authorized(HttpMethod.Post, "/release.php", token);
        req.Content = Json(new { batch_id = batchId });
        await SendAsync<JsonElement>(req, ct);
    }

    /// <summary>Sends the books summary the store's Overview shows.</summary>
    public async Task SendSummaryAsync<TSummary>(string token, TSummary summary, CancellationToken ct = default)
    {
        using var req = Authorized(HttpMethod.Post, "/summary.php", token);
        req.Content = Json(summary);
        await SendAsync<JsonElement>(req, ct);
    }

    /// <summary>Ends the connection on the server.</summary>
    public async Task DisconnectAsync(string token, CancellationToken ct = default)
    {
        using var req = Authorized(HttpMethod.Post, "/disconnect.php", token);
        await SendAsync<JsonElement>(req, ct);
    }

    /// <summary>A code as the merchant typed it, upper-cased with the dash and spaces taken out.</summary>
    public static string NormalizeCode(string code) =>
        new(code.ToUpperInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());

    /// <summary>How many characters a pairing code has, not counting the dash.</summary>
    public const int CodeLength = 6;

    /// <summary>A code as it shows while being typed, such as "k7q4" to "K7Q-4", cut at <see cref="CodeLength"/> characters.</summary>
    public static string FormatCode(string typed)
    {
        var code = NormalizeCode(typed);
        if (code.Length > CodeLength) code = code[..CodeLength];
        return code.Length > 3 ? code[..3] + "-" + code[3..] : code;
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
            throw new ShopifyApiException(
                string.IsNullOrEmpty(error?.ErrorCode) ? $"http_{status}" : error.ErrorCode,
                string.IsNullOrEmpty(error?.Message) ? $"argorobots.com returned HTTP {status}." : error.Message,
                resp.StatusCode,
                resp.Headers.RetryAfter?.Delta);
        }

        var answer = TryRead<T>(json);
        return answer ?? throw new ShopifyApiException("INVALID_RESPONSE", "argorobots.com sent an answer that could not be read.", resp.StatusCode);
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
