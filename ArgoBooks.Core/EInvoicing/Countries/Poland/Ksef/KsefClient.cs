using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ArgoBooks.Core.EInvoicing.Poland.Ksef;

/// <summary>One error KSeF listed, from either its older exception list or its problem-details answer.</summary>
public sealed record KsefError(int Code, string Description, IReadOnlyList<string> Details);

/// <summary>KSeF answered with an error status.</summary>
public sealed class KsefApiException(HttpStatusCode status, IReadOnlyList<KsefError> errors, TimeSpan? retryAfter, string? reasonCode)
    : Exception($"KSeF answered {(int)status}: " + string.Join("; ", errors.Select(e => $"{e.Code} {e.Description} {string.Join(" ", e.Details)}".Trim())))
{
    public HttpStatusCode Status { get; } = status;
    public IReadOnlyList<KsefError> Errors { get; } = errors;
    public TimeSpan? RetryAfter { get; } = retryAfter;

    /// <summary>The reason a 403 gives, such as a missing permission.</summary>
    public string? ReasonCode { get; } = reasonCode;

    /// <summary>Whether asking again later can help: KSeF is busy, down or asked to slow down.</summary>
    public bool Transient => Status is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout || (int)Status >= 500;

    public bool Has(int code) => Errors.Any(e => e.Code == code);
}

public sealed record KsefTokenInfo(string Token, DateTime ValidUntil);

public sealed record KsefStatusInfo(int Code, string Description, IReadOnlyList<string> Details, JsonObject? Extensions);

public sealed record KsefPublicKey(byte[] Certificate, string? PublicKeyId, DateTime ValidFrom, DateTime ValidTo, IReadOnlyList<string> Usage);

public sealed record KsefInvoiceStatus(KsefStatusInfo Status, string? KsefNumber, DateTime? AcquisitionDate, string? InvoiceHash);

public sealed record KsefInvoiceMetadata(string KsefNumber, string InvoiceNumber, DateOnly? IssueDate, DateTime? PermanentStorageDate, string? SellerNip,
    string? SellerName, decimal GrossAmount, string Currency, string? FormCode);

public sealed record KsefMetadataPage(bool HasMore, bool IsTruncated, DateTime? HighWaterMark, IReadOnlyList<KsefInvoiceMetadata> Invoices);

/// <summary>The KSeF API 2.0 calls Argo Books makes, as open-api.json describes them. Every call goes through the HttpClient it is given.</summary>
public sealed class KsefClient(HttpClient http, Uri baseUri)
{
    public async Task<(string Challenge, long TimestampMs)> ChallengeAsync(CancellationToken ct)
    {
        var json = await SendJsonAsync(HttpMethod.Post, "auth/challenge", null, null, ct);
        return (Text(json, "challenge"), json?["timestampMs"]?.GetValue<long>() ?? 0);
    }

    public async Task<IReadOnlyList<KsefPublicKey>> PublicKeysAsync(CancellationToken ct)
    {
        var json = await SendJsonAsync(HttpMethod.Get, "security/public-key-certificates", null, null, ct);
        return (json as JsonArray ?? []).OfType<JsonObject>().Select(k => new KsefPublicKey(
            Convert.FromBase64String(Text(k, "certificate")),
            k["publicKeyId"]?.GetValue<string>(),
            Date(k, "validFrom") ?? DateTime.MinValue,
            Date(k, "validTo") ?? DateTime.MaxValue,
            (k["usage"] as JsonArray ?? []).Select(u => u?.GetValue<string>() ?? string.Empty).ToList())).ToList();
    }

    public async Task<(string Reference, string AuthenticationToken)> TokenSignInAsync(string challenge, string nip, byte[] encryptedToken, string? publicKeyId, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["challenge"] = challenge,
            ["contextIdentifier"] = new JsonObject { ["type"] = "Nip", ["value"] = nip },
            ["encryptedToken"] = Convert.ToBase64String(encryptedToken)
        };
        if (publicKeyId != null)
            body["publicKeyId"] = publicKeyId;
        return SignInAnswer(await SendJsonAsync(HttpMethod.Post, "auth/ksef-token", null, Json(body), ct));
    }

    public async Task<(string Reference, string AuthenticationToken)> SignatureSignInAsync(string signedXml, CancellationToken ct) =>
        SignInAnswer(await SendJsonAsync(HttpMethod.Post, "auth/xades-signature", null, new StringContent(signedXml, Encoding.UTF8, "application/xml"), ct));

    public async Task<KsefStatusInfo> SignInStatusAsync(string reference, string authenticationToken, CancellationToken ct) =>
        Status((await SendJsonAsync(HttpMethod.Get, "auth/rev2/" + Uri.EscapeDataString(reference), authenticationToken, null, ct))?["status"]);

    public async Task<(KsefTokenInfo Access, KsefTokenInfo Refresh)> RedeemAsync(string authenticationToken, CancellationToken ct)
    {
        var json = await SendJsonAsync(HttpMethod.Post, "auth/token/redeem", authenticationToken, null, ct);
        return (Token(json?["accessToken"]), Token(json?["refreshToken"]));
    }

    public async Task<KsefTokenInfo> RefreshAsync(string refreshToken, CancellationToken ct) =>
        Token((await SendJsonAsync(HttpMethod.Post, "auth/token/refresh", refreshToken, null, ct))?["accessToken"]);

    public async Task<(string Reference, DateTime ValidUntil)> OpenSessionAsync(string accessToken, byte[] encryptedKey, byte[] iv, string? publicKeyId, CancellationToken ct)
    {
        var encryption = new JsonObject
        {
            ["encryptedSymmetricKey"] = Convert.ToBase64String(encryptedKey),
            ["initializationVector"] = Convert.ToBase64String(iv)
        };
        if (publicKeyId != null)
            encryption["publicKeyId"] = publicKeyId;
        var body = new JsonObject
        {
            ["formCode"] = new JsonObject { ["systemCode"] = Fa3Codes.SystemCode, ["schemaVersion"] = Fa3Codes.SchemaVersion, ["value"] = "FA" },
            ["encryption"] = encryption
        };
        var json = await SendJsonAsync(HttpMethod.Post, "sessions/online", accessToken, Json(body), ct);
        return (Text(json, "referenceNumber"), Date(json, "validUntil") ?? DateTime.UtcNow.AddHours(12));
    }

    public async Task<string> SendInvoiceAsync(string accessToken, string session, byte[] invoice, byte[] encrypted, bool offline, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["invoiceHash"] = KsefQr.FileHash(invoice),
            ["invoiceSize"] = invoice.Length,
            ["encryptedInvoiceHash"] = KsefQr.FileHash(encrypted),
            ["encryptedInvoiceSize"] = encrypted.Length,
            ["encryptedInvoiceContent"] = Convert.ToBase64String(encrypted),
            ["offlineMode"] = offline
        };
        return Text(await SendJsonAsync(HttpMethod.Post, $"sessions/online/{Uri.EscapeDataString(session)}/invoices", accessToken, Json(body), ct), "referenceNumber");
    }

    public async Task<KsefInvoiceStatus> InvoiceStatusAsync(string accessToken, string session, string invoice, CancellationToken ct)
    {
        var json = await SendJsonAsync(HttpMethod.Get, $"sessions/{Uri.EscapeDataString(session)}/invoices/{Uri.EscapeDataString(invoice)}", accessToken, null, ct);
        return new KsefInvoiceStatus(Status(json?["status"]), json?["ksefNumber"]?.GetValue<string>(), Date(json, "acquisitionDate"), json?["invoiceHash"]?.GetValue<string>());
    }

    /// <summary>The UPO, KSeF's official receipt, for an invoice it numbered in the session.</summary>
    public Task<byte[]> UpoAsync(string accessToken, string session, string ksefNumber, CancellationToken ct) =>
        SendBytesAsync(HttpMethod.Get, $"sessions/{Uri.EscapeDataString(session)}/invoices/ksef/{Uri.EscapeDataString(ksefNumber)}/upo", accessToken, null, ct);

    /// <summary>One page of the invoices the company received (Subject2), stored in KSeF from <paramref name="from"/> on, oldest first.</summary>
    public async Task<KsefMetadataPage> ReceivedAsync(string accessToken, DateTime from, DateTime to, int pageOffset, int pageSize, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["subjectType"] = "Subject2",
            ["dateRange"] = new JsonObject
            {
                ["dateType"] = "PermanentStorage",
                ["from"] = IsoDate(from),
                ["to"] = IsoDate(to),
                ["restrictToPermanentStorageHwmDate"] = true
            }
        };
        var path = $"invoices/query/metadata?sortOrder=Asc&pageOffset={pageOffset.ToString(CultureInfo.InvariantCulture)}&pageSize={pageSize.ToString(CultureInfo.InvariantCulture)}";
        var json = await SendJsonAsync(HttpMethod.Post, path, accessToken, Json(body), ct);
        var invoices = (json?["invoices"] as JsonArray ?? []).OfType<JsonObject>().Select(i => new KsefInvoiceMetadata(
            Text(i, "ksefNumber"),
            i["invoiceNumber"]?.GetValue<string>() ?? string.Empty,
            DateOnly.TryParse(i["issueDate"]?.GetValue<string>(), CultureInfo.InvariantCulture, out var issued) ? issued : null,
            Date(i, "permanentStorageDate"),
            i["seller"]?["nip"]?.GetValue<string>(),
            i["seller"]?["name"]?.GetValue<string>(),
            i["grossAmount"]?.GetValue<decimal>() ?? 0m,
            i["currency"]?.GetValue<string>() ?? "PLN",
            i["formCode"]?["systemCode"]?.GetValue<string>())).ToList();
        return new KsefMetadataPage(json?["hasMore"]?.GetValue<bool>() == true, json?["isTruncated"]?.GetValue<bool>() == true, Date(json, "permanentStorageHwmDate"), invoices);
    }

    public Task<byte[]> DownloadInvoiceAsync(string accessToken, string ksefNumber, CancellationToken ct) =>
        SendBytesAsync(HttpMethod.Get, "invoices/ksef/" + Uri.EscapeDataString(ksefNumber), accessToken, null, ct);

    private async Task<JsonNode?> SendJsonAsync(HttpMethod method, string path, string? bearer, HttpContent? content, CancellationToken ct)
    {
        var bytes = await SendBytesAsync(method, path, bearer, content, ct);
        return bytes.Length == 0 ? null : JsonNode.Parse(bytes);
    }

    private async Task<byte[]> SendBytesAsync(HttpMethod method, string path, string? bearer, HttpContent? content, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, new Uri(baseUri, path)) { Content = content };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("application/xml");
        request.Headers.Add("X-Error-Format", "problem-details");
        if (bearer != null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);

        using var response = await http.SendAsync(request, ct);
        var body = await response.Content.ReadAsByteArrayAsync(ct);
        if (response.IsSuccessStatusCode)
            return body;
        var retryAfter = response.Headers.RetryAfter is { } after
            ? after.Delta ?? (after.Date is { } date ? date - DateTimeOffset.UtcNow : null)
            : null;
        var (errors, reason) = Errors(body, response.StatusCode);
        throw new KsefApiException(response.StatusCode, errors, retryAfter, reason);
    }

    /// <summary>The errors in a KSeF error answer, read from the problem-details form or the older exception list.</summary>
    internal static (IReadOnlyList<KsefError> Errors, string? Reason) Errors(byte[] body, HttpStatusCode status)
    {
        JsonNode? json = null;
        try
        {
            json = body.Length == 0 ? null : JsonNode.Parse(body);
        }
        catch (JsonException)
        {
        }

        var list = new List<KsefError>();
        foreach (var item in json?["exception"]?["exceptionDetailList"] as JsonArray ?? [])
            list.Add(new KsefError(item?["exceptionCode"]?.GetValue<int>() ?? 0, item?["exceptionDescription"]?.GetValue<string>() ?? string.Empty, Strings(item?["details"])));
        foreach (var item in json?["errors"] as JsonArray ?? [])
            list.Add(new KsefError(item?["code"]?.GetValue<int>() ?? 0, item?["description"]?.GetValue<string>() ?? string.Empty, Strings(item?["details"])));
        if (list.Count == 0)
        {
            var text = json?["detail"]?.GetValue<string>() ?? json?["title"]?.GetValue<string>() ?? Encoding.UTF8.GetString(body.Take(300).ToArray());
            list.Add(new KsefError((int)status, text.Trim(), []));
        }
        return (list, json?["reasonCode"]?.GetValue<string>());
    }

    private static (string, string) SignInAnswer(JsonNode? json) => (Text(json, "referenceNumber"), Text(json?["authenticationToken"], "token"));

    private static KsefTokenInfo Token(JsonNode? json) => new(Text(json, "token"), Date(json, "validUntil") ?? DateTime.UtcNow.AddMinutes(10));

    private static KsefStatusInfo Status(JsonNode? json) => new(
        json?["code"]?.GetValue<int>() ?? 0,
        json?["description"]?.GetValue<string>() ?? string.Empty,
        Strings(json?["details"]),
        json?["extensions"] as JsonObject);

    private static List<string> Strings(JsonNode? node) => (node as JsonArray ?? []).Select(d => d?.GetValue<string>()).OfType<string>().ToList();

    private static string Text(JsonNode? json, string name) =>
        json?[name]?.GetValue<string>() ?? throw new FormatException($"KSeF's answer has no {name}.");

    private static DateTime? Date(JsonNode? json, string name) =>
        json?[name]?.GetValue<string>() is { } text && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)
            ? date.UtcDateTime
            : null;

    private static string IsoDate(DateTime date) => DateTime.SpecifyKind(date, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private static StringContent Json(JsonObject body) => new(body.ToJsonString(), Encoding.UTF8, "application/json");
}
