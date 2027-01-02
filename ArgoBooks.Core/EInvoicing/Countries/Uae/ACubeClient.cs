using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.EInvoicing.Emirati;

/// <summary>A-Cube could not be reached, or answered with something other than its API.</summary>
public sealed class ACubeUnreachableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>One answer from A-Cube: the HTTP status, the JSON body when there is one and the raw bytes.</summary>
public sealed record ACubeAnswer(HttpStatusCode Status, JsonNode? Json, byte[] Body)
{
    public bool Ok => (int)Status is >= 200 and < 300;

    /// <summary>A-Cube's own trouble or a rate limit, which passes, rather than a refusal of the document.</summary>
    public bool Passing => Status == HttpStatusCode.TooManyRequests || (int)Status >= 500;

    /// <summary>The messages in an error body: API Platform's violations, its detail or description, or a plain message.</summary>
    public IReadOnlyList<(string? Field, string Text)> Errors
    {
        get
        {
            var found = new List<(string?, string)>();
            if (Json is not JsonObject body)
                return found;
            if (body["violations"] is JsonArray violations)
            {
                foreach (var item in violations.OfType<JsonObject>())
                {
                    if (Text(item["message"]) is { Length: > 0 } message)
                        found.Add((Text(item["propertyPath"]), message));
                }
            }
            if (found.Count == 0 && (Text(body["detail"]) ?? Text(body["hydra:description"]) ?? Text(body["message"]) ?? Text(body["title"])) is { Length: > 0 } text)
                found.Add((null, text));
            return found;
        }
    }

    public static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : node is JsonValue number ? number.ToJsonString() : null;

    /// <summary>The items of a list answer, whether a plain array or a Hydra collection.</summary>
    public IReadOnlyList<JsonObject> Items => Json switch
    {
        JsonArray array => array.OfType<JsonObject>().ToList(),
        JsonObject body => ((body["hydra:member"] ?? body["member"] ?? body["items"] ?? body["data"]) as JsonArray)?.OfType<JsonObject>().ToList() ?? [],
        _ => []
    };
}

/// <summary>
/// Calls A-Cube's UAE API with the business's own sub-account. A-Cube signs in with an email and password and
/// hands back a token that lasts a day, which is kept in memory and asked for again when it runs out or is refused.
/// </summary>
public sealed class ACubeClient
{
    public const string LoginAddress = "https://common.api.acubeapi.com/login";

    private static readonly ConcurrentDictionary<string, (string Token, DateTime Until)> Tokens = new();
    private static readonly TimeSpan TokenLife = TimeSpan.FromHours(23);

    private readonly HttpClient _http;
    private readonly string _email;
    private readonly string _password;
    private readonly EInvoiceEnvironment _environment;
    private readonly Func<DateTime> _now;

    public ACubeClient(HttpClient http, string email, string password, EInvoiceEnvironment environment, Func<DateTime> now)
    {
        _http = http;
        _email = email.Trim();
        _password = password;
        _environment = environment;
        _now = now;
    }

    public string BaseAddress => _environment == EInvoiceEnvironment.Test
        ? UaeFacts.Provider(UaeProvider.ACube).SandboxApi
        : UaeFacts.Provider(UaeProvider.ACube).ProductionApi;

    private string TokenKey => $"{_environment}|{_email.ToLowerInvariant()}";

    /// <summary>Signs in, or reuses today's token. Returns the login's own answer when A-Cube refuses it.</summary>
    public async Task<ACubeAnswer?> SignInAsync(CancellationToken cancellationToken)
    {
        if (Tokens.TryGetValue(TokenKey, out var kept) && kept.Until > _now())
            return null;
        var body = new JsonObject
        {
            ["email"] = _email,
            ["password"] = _password,
            ["environment"] = _environment == EInvoiceEnvironment.Test ? "sandbox" : "production"
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, LoginAddress)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
        };
        var answer = await SendAsync(request, cancellationToken);
        if (answer.Ok && answer.Json?["token"] is JsonValue token && token.TryGetValue<string>(out var value) && value.Length > 0)
        {
            Tokens[TokenKey] = (value, _now() + TokenLife);
            return null;
        }
        return answer;
    }

    public Task<ACubeAnswer> GetAsync(string path, CancellationToken cancellationToken) => CallAsync(HttpMethod.Get, path, null, cancellationToken);

    public Task<ACubeAnswer> PostJsonAsync(string path, JsonObject body, CancellationToken cancellationToken) =>
        CallAsync(HttpMethod.Post, path, () => new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), cancellationToken);

    /// <summary>Sends a PINT AE file as the raw body of an application/xml request.</summary>
    public Task<ACubeAnswer> PostXmlAsync(string path, byte[] xml, CancellationToken cancellationToken) =>
        CallAsync(HttpMethod.Post, path, () =>
        {
            var content = new ByteArrayContent(xml);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/xml") { CharSet = "utf-8" };
            return content;
        }, cancellationToken);

    /// <summary>Forgets every kept token, for tests.</summary>
    internal static void ForgetTokens() => Tokens.Clear();

    /// <summary>Calls the API with the day's token, signing in again once if A-Cube no longer takes it.</summary>
    private async Task<ACubeAnswer> CallAsync(HttpMethod method, string path, Func<HttpContent>? content, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            if (await SignInAsync(cancellationToken) is { } refused)
                return refused;
            using var request = new HttpRequestMessage(method, BaseAddress + path) { Content = content?.Invoke() };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Tokens[TokenKey].Token);
            var answer = await SendAsync(request, cancellationToken);
            if (answer.Status != HttpStatusCode.Unauthorized || attempt > 0)
                return answer;
            Tokens.TryRemove(TokenKey, out _);
        }
    }

    private async Task<ACubeAnswer> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.Accept.ParseAdd("application/json");
        try
        {
            using var response = await _http.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            return new ACubeAnswer(response.StatusCode, Parse(body), body);
        }
        catch (HttpRequestException ex)
        {
            throw new ACubeUnreachableException(ex.Message, ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ACubeUnreachableException("A-Cube did not answer in time.", ex);
        }
    }

    private static JsonNode? Parse(byte[] body)
    {
        var start = 0;
        while (start < body.Length && body[start] is (byte)' ' or (byte)'\n' or (byte)'\r' or (byte)'\t')
            start++;
        if (start == body.Length || body[start] is not ((byte)'{' or (byte)'['))
            return null;
        try
        {
            return JsonNode.Parse(body);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
