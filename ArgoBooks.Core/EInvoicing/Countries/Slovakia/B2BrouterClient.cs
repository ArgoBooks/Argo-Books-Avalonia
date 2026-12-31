using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace ArgoBooks.Core.EInvoicing.Slovak;

/// <summary>B2Brouter could not be reached, or answered with something other than its API.</summary>
public sealed class B2BrouterUnreachableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>One answer from B2Brouter's API: the HTTP status, the JSON body when there is one and the raw bytes.</summary>
public sealed record B2BrouterAnswer(HttpStatusCode Status, JsonNode? Json, byte[] Body)
{
    public bool Ok => (int)Status is >= 200 and < 300;

    /// <summary>The errors in the body, as code and text: {"error": {...}}, {"error": "..."} or {"errors": [...]}.</summary>
    public IReadOnlyList<(string? Code, string Text)> Errors
    {
        get
        {
            var found = new List<(string?, string)>();
            if (Json is not JsonObject body)
                return found;
            switch (body["error"])
            {
                case JsonObject error:
                    found.Add((Text(error["code"]), Text(error["message"]) ?? Text(error["code"]) ?? string.Empty));
                    break;
                case JsonValue error when Text(error) is { } text:
                    found.Add((null, text));
                    break;
            }
            if (body["errors"] is JsonArray errors)
            {
                foreach (var item in errors)
                {
                    var text = item is JsonObject o ? Text(o["error"]) ?? Text(o["message"]) ?? Text(o["description"]) : Text(item);
                    if (!string.IsNullOrWhiteSpace(text))
                        found.Add((item is JsonObject withCode ? Text(withCode["code"]) : null, text));
                }
            }
            return found;
        }
    }

    internal static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : node is JsonValue number ? number.ToJsonString() : null;
}

/// <summary>Calls B2Brouter's REST API with the business's own key, which also picks the system: test_ for the sandbox, stag_ for staging, others live.</summary>
public sealed class B2BrouterClient(HttpClient http, string apiKey)
{
    public const string ApiVersion = "2026-06-26";
    public const string LiveAddress = "https://api.b2brouter.net";
    public const string StagingAddress = "https://api-staging.b2brouter.net";

    /// <summary>True for a key that reaches B2Brouter's sandbox or staging rather than real customers.</summary>
    public static bool IsTestKey(string key) => key.StartsWith("test_", StringComparison.Ordinal) || key.StartsWith("stag_", StringComparison.Ordinal);

    /// <summary>The sandbox shares the live address and is reached by the key alone; staging has its own.</summary>
    public static string BaseAddress(string key) => key.StartsWith("stag_", StringComparison.Ordinal) ? StagingAddress : LiveAddress;

    public Task<B2BrouterAnswer> GetAsync(string path, CancellationToken cancellationToken) => SendAsync(HttpMethod.Get, path, null, cancellationToken);

    public Task<B2BrouterAnswer> DeleteAsync(string path, CancellationToken cancellationToken) => SendAsync(HttpMethod.Delete, path, null, cancellationToken);

    public Task<B2BrouterAnswer> PostAsync(string path, JsonObject? body, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, path, body == null ? null : new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), cancellationToken);

    /// <summary>Uploads a file to an import endpoint as the raw bytes of an application/octet-stream body.</summary>
    public Task<B2BrouterAnswer> UploadAsync(string path, byte[] file, CancellationToken cancellationToken)
    {
        var content = new ByteArrayContent(file);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return SendAsync(HttpMethod.Post, path, content, cancellationToken);
    }

    private async Task<B2BrouterAnswer> SendAsync(HttpMethod method, string path, HttpContent? content, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, BaseAddress(apiKey) + path) { Content = content };
        request.Headers.TryAddWithoutValidation("X-B2B-API-Key", apiKey);
        request.Headers.TryAddWithoutValidation("X-B2B-API-Version", ApiVersion);
        request.Headers.Accept.ParseAdd("application/json");
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            return new B2BrouterAnswer(response.StatusCode, Parse(body), body);
        }
        catch (HttpRequestException ex)
        {
            throw new B2BrouterUnreachableException(ex.Message, ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new B2BrouterUnreachableException("B2Brouter did not answer in time.", ex);
        }
    }

    private static JsonNode? Parse(byte[] body)
    {
        if (body.Length == 0 || body[0] is not ((byte)'{' or (byte)'[' or (byte)' ' or (byte)'\n' or (byte)'\r' or (byte)'\t'))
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
