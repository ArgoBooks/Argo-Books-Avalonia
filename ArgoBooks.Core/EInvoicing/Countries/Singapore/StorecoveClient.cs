using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace ArgoBooks.Core.EInvoicing.Singapore;

/// <summary>Storecove could not be reached, or answered with something other than its API.</summary>
public sealed class StorecoveUnreachableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>One answer from Storecove's API: the HTTP status, the JSON body when there is one and the raw bytes.</summary>
public sealed record StorecoveAnswer(HttpStatusCode Status, JsonNode? Json, byte[] Body)
{
    public bool Ok => (int)Status is >= 200 and < 300;

    /// <summary>The errors in the body: a 422 answers with a list of {source, details}, a C5 request with one object.</summary>
    public IReadOnlyList<(string? Source, string Text)> Errors
    {
        get
        {
            var found = new List<(string?, string)>();
            IEnumerable<JsonNode?> items = Json switch
            {
                JsonArray list => list,
                JsonObject { } one when one["errors"] is JsonArray nested => nested,
                JsonObject { } one => [one],
                _ => []
            };
            foreach (JsonNode? item in items)
            {
                if (item is JsonObject error && (Text(error["details"]) ?? Text(error["message"]) ?? Text(error["error"])) is { Length: > 0 } text)
                    found.Add((Text(error["source"]), text));
                else if (Text(item) is { Length: > 0 } plain)
                    found.Add((null, plain));
            }
            return found;
        }
    }

    internal static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : node is JsonValue number ? number.ToJsonString() : null;
}

/// <summary>Calls Storecove's REST API (https://www.storecove.com/docs) with the business's own API key, sent as a Bearer token.</summary>
public sealed class StorecoveClient(HttpClient http, string apiKey)
{
    public const string Address = "https://api.storecove.com/api/v2";

    public Task<StorecoveAnswer> GetAsync(string path, CancellationToken cancellationToken) => SendAsync(HttpMethod.Get, path, null, cancellationToken);

    public Task<StorecoveAnswer> DeleteAsync(string path, CancellationToken cancellationToken) => SendAsync(HttpMethod.Delete, path, null, cancellationToken);

    public Task<StorecoveAnswer> PostAsync(string path, JsonNode body, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, path, new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), cancellationToken);

    private async Task<StorecoveAnswer> SendAsync(HttpMethod method, string path, HttpContent? content, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, Address + path) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        request.Headers.Accept.ParseAdd("application/json");
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            return new StorecoveAnswer(response.StatusCode, Parse(body), body);
        }
        catch (HttpRequestException ex)
        {
            throw new StorecoveUnreachableException(ex.Message, ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new StorecoveUnreachableException("Storecove did not answer in time.", ex);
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

    /// <summary>Whether an answer means the key itself is the problem, so the outbox waits for the business to fix it.</summary>
    public static bool IsKeyProblem(StorecoveAnswer answer) => answer.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;

    /// <summary>Whether an answer is worth asking again later: rate limits, conflicts and Storecove's own outages.</summary>
    public static bool IsPassing(StorecoveAnswer answer) =>
        answer.Status is HttpStatusCode.TooManyRequests or HttpStatusCode.Conflict or HttpStatusCode.RequestTimeout || (int)answer.Status >= 500;
}
