using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace ArgoBooks.Core.EInvoicing.Peruvian;

/// <summary>Nubefact could not be reached, or did not answer in time.</summary>
public sealed class NubefactUnreachableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>One answer from Nubefact's API: the HTTP status and the JSON body, which holds either the comprobante or an error and its code.</summary>
public sealed record NubefactAnswer(HttpStatusCode Status, JsonObject? Json)
{
    // Nubefact's error codes, from its manual "NUBEFACT DOC API JSON V1".
    public const int TokenRefused = 10;
    public const int RutaWrong = 11;
    public const int ContentType = 12;
    public const int BadFormat = 20;
    public const int OperationFailed = 21;
    public const int OutOfPeriod = 22;
    public const int AlreadyExists = 23;
    public const int NotFound = 24;
    public const int InternalError = 40;
    public const int Suspended = 50;
    public const int SuspendedForPayment = 51;

    /// <summary>The error's text, when Nubefact answered with one.</summary>
    public string? Error => Text(Json?["errors"]);

    public int? ErrorCode => Json?["codigo"] is JsonValue value && int.TryParse(Text(value), NumberStyles.Integer, CultureInfo.InvariantCulture, out var code) ? code : null;

    public bool Ok => (int)Status is >= 200 and < 300 && Json != null && Json["errors"] == null;

    /// <summary>True for an outage, a rate limit or Nubefact's own internal error, which passes, so the outbox tries again later.</summary>
    public bool Passing => ErrorCode == InternalError || Status is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout
                           || ((int)Status >= 500 && ErrorCode == null);

    internal static string? Text(JsonNode? node) => node switch
    {
        JsonValue value when value.TryGetValue<string>(out var text) => text.Trim() is { Length: > 0 } trimmed ? trimmed : null,
        JsonValue value when value.TryGetValue<bool>(out _) => null,
        JsonValue other => other.ToJsonString(),
        JsonArray list => string.Join("; ", list.Select(Text).OfType<string>()) is { Length: > 0 } joined ? joined : null,
        _ => null
    };
}

/// <summary>Calls the ruta of the business's own Nubefact account with its token: every operation is a JSON POST to that one address.</summary>
public sealed class NubefactClient(HttpClient http, string ruta, string token)
{
    /// <summary>A ruta Nubefact gives, an https address on nubefact.com such as https://api.nubefact.com/api/v1/…</summary>
    public static bool IsRuta(string? ruta) =>
        Uri.TryCreate(ruta?.Trim(), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
        && (uri.Host == "nubefact.com" || uri.Host.EndsWith(".nubefact.com", StringComparison.OrdinalIgnoreCase))
        && uri.AbsolutePath.Length > 1;

    public Task<NubefactAnswer> PostAsync(JsonObject body, CancellationToken cancellationToken) =>
        PostRawAsync(Encoding.UTF8.GetBytes(body.ToJsonString()), cancellationToken);

    /// <summary>Posts a body that is already JSON, such as the comprobante the issuer wrote, byte for byte.</summary>
    public async Task<NubefactAnswer> PostRawAsync(byte[] json, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, ruta.Trim());
        var content = new ByteArrayContent(json);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        request.Content = content;
        // Nubefact takes the token on its own in the Authorization header, with no scheme before it.
        request.Headers.TryAddWithoutValidation("Authorization", token.Trim());
        request.Headers.Accept.ParseAdd("application/json");
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            return new NubefactAnswer(response.StatusCode, Parse(body));
        }
        catch (HttpRequestException ex)
        {
            throw new NubefactUnreachableException(ex.Message, ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new NubefactUnreachableException("Nubefact did not answer in time.", ex);
        }
    }

    /// <summary>Downloads a file Nubefact links to, such as the signed XML or SUNAT's CDR, or null when it isn't there yet.</summary>
    public async Task<byte[]?> DownloadAsync(string? link, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return null;
        try
        {
            using var response = await http.GetAsync(uri, cancellationToken);
            if (!response.IsSuccessStatusCode)
                return null;
            var body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            return body.Length > 0 ? body : null;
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

    private static JsonObject? Parse(byte[] body)
    {
        try
        {
            return body.Length == 0 ? null : JsonNode.Parse(body) as JsonObject;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
