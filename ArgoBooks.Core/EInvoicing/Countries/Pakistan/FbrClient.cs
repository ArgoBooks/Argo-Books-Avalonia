using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ArgoBooks.Core.EInvoicing.Pakistani;

/// <summary>PRAL's gateway could not be reached, or did not answer in time.</summary>
public sealed class FbrUnreachableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>One answer from PRAL's gateway: the HTTP status, the JSON body when there is one and the raw bytes.</summary>
public sealed record FbrAnswer(HttpStatusCode Status, JsonNode? Json, byte[] Body)
{
    public bool Ok => (int)Status is >= 200 and < 300;

    /// <summary>True for an outage, which passes, so the outbox tries again later (DI API v1.12, section 4.1.6).</summary>
    public bool Passing => Status is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout || (int)Status >= 500;

    public bool Unauthorized => Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;
}

/// <summary>One item's answer: 00 with the item's FBR number, or 01 with FBR's error code and words.</summary>
public sealed record FbrItemStatus(int Line, string? StatusCode, string? InvoiceNo, string? ErrorCode, string? Error)
{
    public bool Valid => StatusCode == "00";
}

/// <summary>
/// What postinvoicedata and validateinvoicedata answer (DI API v1.12, sections 4.1.3 to 4.2.4). A top-level 00 can still
/// hold refused items, so the invoice counts as valid only when every item is 00 too.
/// </summary>
public sealed record FbrResponse(string? InvoiceNumber, string? Dated, string? StatusCode, string? ErrorCode, string? Error, IReadOnlyList<FbrItemStatus> Items)
{
    public bool Valid => StatusCode == "00" && Items.All(i => i.Valid) && string.IsNullOrWhiteSpace(ErrorCode);

    /// <summary>When FBR received it, in Pakistan time, as FBR writes it ("2025-05-13 12:01:41").</summary>
    public DateTime? ReceivedInPakistan =>
        DateTime.TryParseExact(Dated, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : null;

    public static FbrResponse? Read(JsonNode? json)
    {
        if (json is not JsonObject body)
            return null;
        var validation = body["validationResponse"] as JsonObject;
        var items = (validation?["invoiceStatuses"] as JsonArray)?.OfType<JsonObject>().Select((item, i) => new FbrItemStatus(
            int.TryParse(FbrClient.Text(item["itemSNo"]), NumberStyles.Integer, CultureInfo.InvariantCulture, out var line) ? line : i + 1,
            FbrClient.Text(item["statusCode"]), FbrClient.Text(item["invoiceNo"]), FbrClient.Text(item["errorCode"]), FbrClient.Text(item["error"]))).ToList() ?? [];
        if (validation == null && FbrClient.Text(body["invoiceNumber"]) == null)
            return null;
        return new FbrResponse(FbrClient.Text(body["invoiceNumber"]), FbrClient.Text(body["dated"]), FbrClient.Text(validation?["statusCode"]),
            FbrClient.Text(validation?["errorCode"]), FbrClient.Text(validation?["error"]), items);
    }
}

/// <summary>Calls PRAL's DI gateway with the business's own security token, which also picks sandbox or production for the reference APIs.</summary>
public sealed class FbrClient(HttpClient http, string token)
{
    public const string ProvincesUrl = "https://gw.fbr.gov.pk/pdi/v1/provinces";
    public const string UnitsUrl = "https://gw.fbr.gov.pk/pdi/v1/uom";
    public const string RegistrationTypeUrl = "https://gw.fbr.gov.pk/dist/v1/Get_Reg_Type";
    public const string ActiveTaxpayerUrl = "https://gw.fbr.gov.pk/dist/v1/statl";

    /// <summary>The units FBR takes for an HS code on a sale reported in Annex-C, which is sales annexure 3 (DI API v1.12, section 5.9).</summary>
    public static string HsUnitsUrl(string hsCode) =>
        "https://gw.fbr.gov.pk/pdi/v2/HS_UOM?hs_code=" + Uri.EscapeDataString(hsCode) + "&annexure_id=3";

    public Task<FbrAnswer> GetAsync(string url, CancellationToken cancellationToken) => SendAsync(HttpMethod.Get, url, null, cancellationToken);

    public Task<FbrAnswer> PostAsync(string url, JsonNode body, CancellationToken cancellationToken) =>
        PostAsync(url, Encoding.UTF8.GetBytes(body.ToJsonString()), cancellationToken);

    /// <summary>Posts a body that is already JSON, such as the request file the issuer wrote, byte for byte.</summary>
    public Task<FbrAnswer> PostAsync(string url, byte[] json, CancellationToken cancellationToken)
    {
        var content = new ByteArrayContent(json);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        return SendAsync(HttpMethod.Post, url, content, cancellationToken);
    }

    private async Task<FbrAnswer> SendAsync(HttpMethod method, string url, HttpContent? content, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, url) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.ParseAdd("application/json");
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            return new FbrAnswer(response.StatusCode, Parse(body), body);
        }
        catch (HttpRequestException ex)
        {
            throw new FbrUnreachableException(ex.Message, ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new FbrUnreachableException("PRAL did not answer in time.", ex);
        }
    }

    // FBR's samples spell some keys in odd cases, such as hS_CODE and uoM_ID, so keys are matched without regard to case.
    private static readonly JsonNodeOptions Keys = new() { PropertyNameCaseInsensitive = true };

    private static JsonNode? Parse(byte[] body)
    {
        try
        {
            return body.Length == 0 ? null : JsonNode.Parse(body, Keys);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>A value as text, whether FBR sent it as a string or a number; null for null or empty.</summary>
    internal static string? Text(JsonNode? node) => node switch
    {
        JsonValue value when value.TryGetValue<string>(out var text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim(),
        JsonValue other => other.ToJsonString(),
        _ => null
    };
}
