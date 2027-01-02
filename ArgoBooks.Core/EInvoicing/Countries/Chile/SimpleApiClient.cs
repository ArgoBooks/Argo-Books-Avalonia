using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace ArgoBooks.Core.EInvoicing.Chilean;

/// <summary>SimpleAPI could not be reached, or did not answer in time.</summary>
public sealed class SimpleApiUnreachableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>A file sent with a SimpleAPI call, such as the certificate, the CAF or a signed DTE.</summary>
public sealed record SimpleApiFile(string FileName, byte[] Content, string MediaType);

/// <summary>One answer from SimpleAPI: the HTTP status and the body, which is XML, JSON or a picture depending on the call.</summary>
public sealed record SimpleApiAnswer(HttpStatusCode Status, byte[] Body)
{
    public bool Ok => (int)Status is >= 200 and < 300 && Body.Length > 0;

    public bool KeyRefused => Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;

    /// <summary>True for an outage or the rate limit of three calls a second, which passes, so the outbox tries again later; a 500 with a message is SimpleAPI's refusal.</summary>
    public bool Passing => Status is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout or HttpStatusCode.BadGateway
                               or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout
                           || (Status == HttpStatusCode.InternalServerError && Message == null);

    public JsonNode? Json
    {
        get
        {
            try
            {
                return Body.Length == 0 || Body[0] is not ((byte)'{' or (byte)'[') ? null : JsonNode.Parse(Body);
            }
            catch (System.Text.Json.JsonException)
            {
                return null;
            }
        }
    }

    /// <summary>SimpleAPI's own words for what went wrong, from whichever field it put them in, or its plain text.</summary>
    public string? Message
    {
        get
        {
            if (Json is JsonObject json)
            {
                var parts = new[] { "glosa", "mensaje", "message", "responseXml", "title", "errores", "detail" }
                    .Select(name => SimpleApiJson.Text(SimpleApiJson.Field(json, name)))
                    .OfType<string>()
                    .Distinct()
                    .ToList();
                return parts.Count > 0 ? string.Join(" — ", parts) : null;
            }
            var text = Encoding.Latin1.GetString(Body).Trim();
            return text.Length == 0 ? null : text.Length > 300 ? text[..300] : text;
        }
    }
}

/// <summary>Reads SimpleAPI's JSON, whose field names come in either case.</summary>
public static class SimpleApiJson
{
    public static JsonNode? Field(JsonObject? json, string name) =>
        json?.FirstOrDefault(p => string.Equals(p.Key, name, StringComparison.OrdinalIgnoreCase)).Value;

    public static string? Text(JsonNode? node) => node switch
    {
        JsonValue value when value.TryGetValue<string>(out var text) => text.Trim() is { Length: > 0 } trimmed ? trimmed : null,
        JsonValue value when value.TryGetValue<bool>(out _) => null,
        JsonValue other => other.ToJsonString(),
        JsonArray list => string.Join("; ", list.Select(i => i is JsonObject o ? Text(Field(o, "descripcion")) ?? o.ToJsonString() : Text(i)).OfType<string>()) is { Length: > 0 } joined
            ? joined
            : null,
        _ => null
    };

    public static long? Number(JsonNode? node) =>
        node is JsonValue value && (value.TryGetValue<long>(out var number) || (long.TryParse(Text(value), out number))) ? number : null;
}

/// <summary>
/// Calls SimpleAPI with the business's own key. SimpleAPI keeps nothing, so every call sends the certificate and, to sign, the CAF,
/// as a multipart form with the call's JSON in "input" and the files in "files", "files2" and on.
/// </summary>
public sealed class SimpleApiClient(HttpClient http, string apiKey)
{
    public const string BaseAddress = "https://api.simpleapi.cl";

    /// <summary>The gap kept between calls, since SimpleAPI takes at most three a second; tests set it to zero.</summary>
    internal static TimeSpan Pace { get; set; } = TimeSpan.FromMilliseconds(350);

    private static readonly SemaphoreSlim Turn = new(1, 1);
    private static DateTime _lastCall = DateTime.MinValue;

    public Task<SimpleApiAnswer> GetAsync(string path, CancellationToken cancellationToken) =>
        SendAsync(() => new HttpRequestMessage(HttpMethod.Get, BaseAddress + path), cancellationToken);

    public Task<SimpleApiAnswer> PostAsync(string path, JsonObject? input, IReadOnlyList<SimpleApiFile> files, CancellationToken cancellationToken) =>
        SendAsync(() =>
        {
            var form = new MultipartFormDataContent();
            if (input != null)
                form.Add(new StringContent(input.ToJsonString(), Encoding.UTF8), "input");
            for (var i = 0; i < files.Count; i++)
            {
                var part = new ByteArrayContent(files[i].Content);
                part.Headers.ContentType = MediaTypeHeaderValue.Parse(files[i].MediaType);
                form.Add(part, i == 0 ? "files" : "files" + (i + 1), files[i].FileName);
            }
            return new HttpRequestMessage(HttpMethod.Post, BaseAddress + path) { Content = form };
        }, cancellationToken);

    private async Task<SimpleApiAnswer> SendAsync(Func<HttpRequestMessage> build, CancellationToken cancellationToken)
    {
        await Turn.WaitAsync(cancellationToken);
        try
        {
            var wait = _lastCall + Pace - DateTime.UtcNow;
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, cancellationToken);
            using var request = build();
            // SimpleAPI takes the key on its own in the Authorization header, with no scheme before it.
            request.Headers.TryAddWithoutValidation("Authorization", apiKey.Trim());
            using var response = await http.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            return new SimpleApiAnswer(response.StatusCode, body);
        }
        catch (HttpRequestException ex)
        {
            throw new SimpleApiUnreachableException(ex.Message, ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SimpleApiUnreachableException("SimpleAPI did not answer in time.", ex);
        }
        finally
        {
            _lastCall = DateTime.UtcNow;
            Turn.Release();
        }
    }
}
