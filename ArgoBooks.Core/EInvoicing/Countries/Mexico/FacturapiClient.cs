using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>Facturapi could not be reached, or did not answer in time.</summary>
public sealed class FacturapiUnreachableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>One detail of a Facturapi error: its subcode, the field it is about and its text.</summary>
public sealed record FacturapiError(string? Code, string? Path, string Message);

/// <summary>One answer from Facturapi's API: the HTTP status, the JSON body when there is one and the raw bytes.</summary>
public sealed record FacturapiAnswer(HttpStatusCode Status, JsonNode? Json, byte[] Body)
{
    public bool Ok => (int)Status is >= 200 and < 300;

    /// <summary>True for an outage or a rate limit, which passes, so the outbox tries again later.</summary>
    public bool Passing => Status is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout || (int)Status >= 500;

    /// <summary>Facturapi's stable root error code, such as authentication_error, when the body has one.</summary>
    public string? Code => Text(Json?["code"]);

    /// <summary>The error's own message and every detail, in the order Facturapi gives them.</summary>
    public IReadOnlyList<FacturapiError> Errors
    {
        get
        {
            var found = new List<FacturapiError>();
            if (Json is not JsonObject body || Ok)
                return found;
            if (body["errors"] is JsonArray details)
            {
                foreach (var detail in details.OfType<JsonObject>())
                {
                    if (Text(detail["message"]) is { Length: > 0 } message)
                        found.Add(new FacturapiError(Text(detail["code"]), Text(detail["path"]), message));
                }
            }
            if (found.Count == 0 && Text(body["message"]) is { Length: > 0 } text)
                found.Add(new FacturapiError(Code, Text(body["path"]), text));
            return found;
        }
    }

    internal static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : node is JsonValue other ? other.ToJsonString() : null;
}

/// <summary>Calls Facturapi's REST API with the organization's own secret key, which also picks the environment: sk_test_ never reaches the SAT.</summary>
public sealed class FacturapiClient(HttpClient http, string secretKey)
{
    public const string BaseAddress = "https://www.facturapi.io/v2";

    public static bool IsTestKey(string key) => key.StartsWith("sk_test_", StringComparison.Ordinal);

    public static bool IsLiveKey(string key) => key.StartsWith("sk_live_", StringComparison.Ordinal);

    /// <summary>True for the account's user key, which manages organizations but can't stamp.</summary>
    public static bool IsUserKey(string key) => key.StartsWith("sk_user_", StringComparison.Ordinal);

    public Task<FacturapiAnswer> GetAsync(string path, CancellationToken cancellationToken) => SendAsync(HttpMethod.Get, path, null, cancellationToken);

    public Task<FacturapiAnswer> DeleteAsync(string path, CancellationToken cancellationToken) => SendAsync(HttpMethod.Delete, path, null, cancellationToken);

    public Task<FacturapiAnswer> PostAsync(string path, JsonNode? body, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, path, body == null ? null : new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), cancellationToken);

    public Task<FacturapiAnswer> PutAsync(string path, JsonNode? body, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Put, path, body == null ? null : new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), cancellationToken);

    /// <summary>Posts a body that is already JSON, such as the request file the issuer wrote, byte for byte.</summary>
    public Task<FacturapiAnswer> PostRawAsync(string path, byte[] json, CancellationToken cancellationToken)
    {
        var content = new ByteArrayContent(json);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        return SendAsync(HttpMethod.Post, path, content, cancellationToken);
    }

    private async Task<FacturapiAnswer> SendAsync(HttpMethod method, string path, HttpContent? content, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, BaseAddress + path) { Content = content };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", secretKey);
        request.Headers.Accept.ParseAdd("application/json");
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            return new FacturapiAnswer(response.StatusCode, Parse(body), body);
        }
        catch (HttpRequestException ex)
        {
            throw new FacturapiUnreachableException(ex.Message, ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new FacturapiUnreachableException("Facturapi did not answer in time.", ex);
        }
    }

    // Downloads such as the stamped XML or the PDF come back as files, so only a body that starts like JSON is parsed.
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
