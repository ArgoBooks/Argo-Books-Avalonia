using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace ArgoBooks.Core.EInvoicing.French;

/// <summary>Super PDP could not be reached, through its own address or its EU proxy.</summary>
public sealed class SuperPdpUnreachableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>One answer from Super PDP's API: the HTTP status, the JSON body when there is one and the raw bytes.</summary>
public sealed record SuperPdpAnswer(HttpStatusCode Status, JsonNode? Json, byte[] Body)
{
    public bool Ok => (int)Status is >= 200 and < 300;

    /// <summary>The message of an http_ko body, or an OAuth error's description; shown as is, never parsed.</summary>
    public string? Message => Json is JsonObject body
        ? SuperPdpClient.Text(body["message"]) ?? SuperPdpClient.Text(body["error_description"]) ?? SuperPdpClient.Text(body["error"])
        : null;
}

/// <summary>
/// Calls Super PDP's API (OpenAPI 1.45.0.beta) on the business's own API application: an OAuth2 client-credentials token from
/// /oauth2/token, then Bearer calls under /v1.beta. Its servers refuse addresses outside the EU, so the client falls back to the EU proxy.
/// </summary>
public sealed class SuperPdpClient(HttpClient http, string? clientId, string? clientSecret, bool viaProxy, TimeProvider clock)
{
    public const string Host = "https://api.superpdp.tech";
    public const string EuProxyHost = "https://euproxy.superpdp.tech";

    // Tokens last about half an hour; one is renewed a little before its end so a call never goes out on a token about to lapse.
    private static readonly TimeSpan TokenMargin = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan DefaultTokenLife = TimeSpan.FromMinutes(30);
    private static readonly ConcurrentDictionary<string, (string Token, DateTime Until)> Tokens = new();

    /// <summary>True once calls go through the EU proxy, because Super PDP refused this computer's address.</summary>
    public bool ViaProxy { get; private set; } = viaProxy;

    public bool HasCredentials => !string.IsNullOrWhiteSpace(clientId) && !string.IsNullOrWhiteSpace(clientSecret);

    private string BaseAddress => ViaProxy ? EuProxyHost : Host;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public Task<SuperPdpAnswer> GetAsync(string path, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Get, path, () => null, signedIn: true, cancellationToken);

    /// <summary>Downloads a file, such as a received invoice in its original format, which comes back as PDF or XML rather than JSON.</summary>
    public Task<SuperPdpAnswer> GetFileAsync(string path, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Get, path, () => null, signedIn: true, cancellationToken, accept: "*/*");

    /// <summary>A call to a route that needs no token, such as the national directory.</summary>
    public Task<SuperPdpAnswer> GetPublicAsync(string path, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Get, path, () => null, signedIn: false, cancellationToken);

    public Task<SuperPdpAnswer> PostAsync(string path, JsonNode? body, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, path, () => body == null ? null : Json(body), signedIn: true, cancellationToken);

    public Task<SuperPdpAnswer> PatchAsync(string path, JsonNode body, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Patch, path, () => Json(body), signedIn: true, cancellationToken);

    public Task<SuperPdpAnswer> DeleteAsync(string path, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Delete, path, () => null, signedIn: true, cancellationToken);

    /// <summary>Posts a file as the raw body, as POST /v1.beta/invoices takes a Factur-X PDF.</summary>
    public Task<SuperPdpAnswer> UploadAsync(string path, byte[] file, string mediaType, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, path, () =>
        {
            var content = new ByteArrayContent(file);
            content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
            return content;
        }, signedIn: true, cancellationToken);

    /// <summary>Forgets every token held, as a test does between cases.</summary>
    internal static void ForgetTokens() => Tokens.Clear();

    private async Task<SuperPdpAnswer> SendAsync(HttpMethod method, string path, Func<HttpContent?> content, bool signedIn, CancellationToken cancellationToken,
        string accept = "application/json")
    {
        if (!signedIn)
            return await CallAsync(method, path, content, null, mayMove: true, cancellationToken, accept);

        var (token, refused) = await TokenAsync(renew: false, cancellationToken);
        if (refused != null)
            return refused;
        var answer = await CallAsync(method, path, content, token, mayMove: false, cancellationToken, accept);
        if (answer.Status != HttpStatusCode.Unauthorized)
            return answer;

        // A token can lapse before its stated end, so it is renewed once before the credentials are blamed.
        (token, refused) = await TokenAsync(renew: true, cancellationToken);
        return refused ?? await CallAsync(method, path, content, token, mayMove: false, cancellationToken, accept);
    }

    private async Task<(string? Token, SuperPdpAnswer? Refused)> TokenAsync(bool renew, CancellationToken cancellationToken)
    {
        if (!HasCredentials)
            return (null, new SuperPdpAnswer(HttpStatusCode.Unauthorized, null, []));
        if (!renew && Tokens.TryGetValue(TokenKey, out var held) && held.Until > Now)
            return (held.Token, null);

        var answer = await CallAsync(HttpMethod.Post, "/oauth2/token", () => new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = clientId!.Trim(),
            ["client_secret"] = clientSecret!.Trim()
        }), null, mayMove: true, cancellationToken);

        if (!answer.Ok)
        {
            // OAuth answers a wrong client with 400 or 401; either way it is the credentials, while an outage stays an outage.
            var status = (int)answer.Status;
            return (null, status is >= 400 and < 500 and not 403 and not 408 and not 429 ? answer with { Status = HttpStatusCode.Unauthorized } : answer);
        }
        if (Text(answer.Json?["access_token"]) is not { Length: > 0 } token)
            throw new SuperPdpUnreachableException("Super PDP's token answer held no access token.");
        var life = answer.Json?["expires_in"] is JsonValue seconds && seconds.TryGetValue<int>(out var s) && s > 0 ? TimeSpan.FromSeconds(s) : DefaultTokenLife;
        Tokens[TokenKey] = (token, Now + life - (life > TokenMargin * 2 ? TokenMargin : TimeSpan.Zero));
        return (token, null);
    }

    // The secret is part of the key through its hash, so a changed secret never reuses the old one's token.
    private string TokenKey => BaseAddress + "|" + clientId!.Trim() + "|" +
                               Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(clientSecret!.Trim())))[..16];

    private async Task<SuperPdpAnswer> CallAsync(HttpMethod method, string path, Func<HttpContent?> content, string? token, bool mayMove,
        CancellationToken cancellationToken, string accept = "application/json")
    {
        try
        {
            var answer = await OnceAsync(method, path, content(), token, accept, cancellationToken);
            if (!mayMove || !RefusesAddress(answer))
                return answer;
        }
        catch (SuperPdpUnreachableException) when (mayMove)
        {
        }

        // Super PDP refuses addresses outside the EU and offers its EU proxy for them; the host that answers is kept for the next calls.
        ViaProxy = !ViaProxy;
        try
        {
            var moved = await OnceAsync(method, path, content(), token, accept, cancellationToken);
            if (RefusesAddress(moved))
                ViaProxy = !ViaProxy;
            return moved;
        }
        catch (SuperPdpUnreachableException)
        {
            ViaProxy = !ViaProxy;
            throw;
        }
    }

    // A refusal of the caller's address comes from in front of the API, so it carries no JSON body.
    private static bool RefusesAddress(SuperPdpAnswer answer) => answer.Status == HttpStatusCode.Forbidden && answer.Json == null;

    private async Task<SuperPdpAnswer> OnceAsync(HttpMethod method, string path, HttpContent? content, string? token, string accept,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, BaseAddress + path) { Content = content };
        if (token != null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.ParseAdd(accept);
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            return new SuperPdpAnswer(response.StatusCode, Parse(body), body);
        }
        catch (HttpRequestException ex)
        {
            throw new SuperPdpUnreachableException(ex.Message, ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SuperPdpUnreachableException("Super PDP did not answer in time.", ex);
        }
    }

    private static JsonNode? Parse(byte[] body)
    {
        var start = Array.FindIndex(body, b => b is not ((byte)' ' or (byte)'\n' or (byte)'\r' or (byte)'\t'));
        if (start < 0 || body[start] is not ((byte)'{' or (byte)'['))
            return null;
        try
        {
            return JsonNode.Parse(body);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : node is JsonValue number ? number.ToJsonString() : null;

    private static StringContent Json(JsonNode body) => new(body.ToJsonString(), Encoding.UTF8, "application/json");
}
