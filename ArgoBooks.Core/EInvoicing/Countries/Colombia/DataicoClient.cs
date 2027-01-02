using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ArgoBooks.Core.EInvoicing.Colombian;

/// <summary>Dataico could not be reached, or did not answer in time.</summary>
public sealed class DataicoUnreachableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>One error Dataico or DIAN gave: the DIAN rule when the text names one, the field it is about and the text.</summary>
public sealed record DataicoError(string? Rule, string? Path, string Message);

/// <summary>One answer from Dataico's API: the HTTP status, the JSON body when there is one and the raw bytes.</summary>
public sealed partial record DataicoAnswer(HttpStatusCode Status, JsonNode? Json, byte[] Body)
{
    public bool Ok => (int)Status is >= 200 and < 300;

    /// <summary>True for an outage or a rate limit, which passes, so the outbox tries again later.</summary>
    public bool Passing => Status is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout or HttpStatusCode.BadGateway
        or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;

    public bool TokenRefused => Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;

    /// <summary>
    /// Every error in the body, whichever of Dataico's two shapes it takes: a list of messages with their path,
    /// or fields that each hold their own messages, such as customer.party_type.
    /// </summary>
    public IReadOnlyList<DataicoError> Errors
    {
        get
        {
            var found = new List<DataicoError>();
            if (Json is not JsonObject body)
                return found;
            foreach (var key in new[] { "errors", "dian_messages", "dian-messages", "messages" })
                Collect(body[key], null, found);
            return found;
        }
    }

    private static void Collect(JsonNode? node, string? path, List<DataicoError> found)
    {
        switch (node)
        {
            case JsonArray list:
                foreach (var item in list)
                {
                    if (item is JsonObject error && (Text(error["message"]) ?? Text(error["error"])) is { } message)
                        found.Add(Error(message, PathOf(error["path"]) ?? path));
                    else
                        Collect(item, path, found);
                }
                break;
            case JsonObject fields:
                foreach (var (name, value) in fields)
                    Collect(value, path == null ? name : path + "." + name, found);
                break;
            case JsonValue value when Text(value) is { Length: > 0 } text:
                found.Add(Error(text, path));
                break;
        }
    }

    private static DataicoError Error(string message, string? path) =>
        new(RulePattern().Match(message) is { Success: true } rule ? rule.Groups["rule"].Value : null, path, message.Trim());

    private static string? PathOf(JsonNode? node) => node switch
    {
        JsonArray parts => string.Join(".", parts.Select(p => Text(p)).OfType<string>()),
        _ => Text(node)
    };

    internal static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : node is JsonValue other ? other.ToJsonString() : null;

    // DIAN writes each message as "Regla: FAK55, Rechazo: ...", and some providers leave the word out.
    [GeneratedRegex(@"\b(?<rule>(?:FA|CA|DA|NS|NIE|DS|CB|CT)[A-Z]{0,2}\d{2,3}[a-z]?)\b")]
    private static partial Regex RulePattern();
}

/// <summary>Calls Dataico's REST API with the business's own API key in the auth-token header.</summary>
public sealed class DataicoClient(HttpClient http, string token, string baseAddress = DataicoClient.InvoicingAddress)
{
    /// <summary>The address Dataico's published API description gives for invoices, notes, documentos soporte and numberings.</summary>
    public const string InvoicingAddress = "https://api.dataico.com/dataico_api/v2";

    /// <summary>The address Dataico's published nómina API description gives.</summary>
    public const string PayrollAddress = "https://api.dataico.com/payroll-api/v2";

    public Task<DataicoAnswer> GetAsync(string path, CancellationToken cancellationToken) => SendAsync(HttpMethod.Get, path, null, cancellationToken);

    public Task<DataicoAnswer> PostAsync(string path, JsonNode? body, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, path, body == null ? null : new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), cancellationToken);

    public Task<DataicoAnswer> PutAsync(string path, JsonNode? body, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Put, path, body == null ? null : new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), cancellationToken);

    /// <summary>Posts a body that is already JSON, such as the request file the issuer wrote, byte for byte.</summary>
    public Task<DataicoAnswer> PostRawAsync(string path, byte[] json, CancellationToken cancellationToken)
    {
        var content = new ByteArrayContent(json);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        return SendAsync(HttpMethod.Post, path, content, cancellationToken);
    }

    /// <summary>Downloads a file Dataico links to, such as a document's PDF or XML, or null when it can't be had.</summary>
    public async Task<byte[]?> DownloadAsync(string url, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return null;
        try
        {
            using var response = await http.GetAsync(uri, cancellationToken);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync(cancellationToken) : null;
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    private async Task<DataicoAnswer> SendAsync(HttpMethod method, string path, HttpContent? content, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, baseAddress + path) { Content = content };
        request.Headers.TryAddWithoutValidation("auth-token", token);
        request.Headers.Accept.ParseAdd("application/json");
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            return new DataicoAnswer(response.StatusCode, Parse(body), body);
        }
        catch (HttpRequestException ex)
        {
            throw new DataicoUnreachableException(ex.Message, ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new DataicoUnreachableException("Dataico did not answer in time.", ex);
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
