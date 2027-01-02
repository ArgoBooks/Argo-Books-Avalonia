using System.Net;
using System.Net.Http.Headers;
using System.Text;
using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.EInvoicing.Saudi;

/// <summary>One of ZATCA's validation messages.</summary>
public sealed class ZatcaMessage
{
    [JsonPropertyName("type")] public string? Type { get; set; }
    [JsonPropertyName("code")] public string? Code { get; set; }
    [JsonPropertyName("category")] public string? Category { get; set; }
    [JsonPropertyName("message")] public string? Message { get; set; }
    [JsonPropertyName("status")] public string? Status { get; set; }
}

public sealed class ZatcaValidation
{
    [JsonPropertyName("infoMessages")] public List<ZatcaMessage>? Info { get; set; }
    [JsonPropertyName("warningMessages")] public List<ZatcaMessage>? Warnings { get; set; }
    [JsonPropertyName("errorMessages")] public List<ZatcaMessage>? Errors { get; set; }
    [JsonPropertyName("status")] public string? Status { get; set; }
}

/// <summary>ZATCA's answer to a document: reported or cleared, the cleared XML, and its messages.</summary>
public sealed class ZatcaDocumentAnswer
{
    [JsonPropertyName("validationResults")] public ZatcaValidation? Validation { get; set; }
    [JsonPropertyName("reportingStatus")] public string? ReportingStatus { get; set; }
    [JsonPropertyName("clearanceStatus")] public string? ClearanceStatus { get; set; }
    [JsonPropertyName("clearedInvoice")] public string? ClearedInvoice { get; set; }

    [JsonIgnore] public HttpStatusCode Http { get; set; }

    [JsonIgnore] public List<ZatcaMessage> Errors => Validation?.Errors ?? [];
    [JsonIgnore] public List<ZatcaMessage> Warnings => Validation?.Warnings ?? [];

    /// <summary>200 and 202 are accepted; 202 carries warnings, which need no resending.</summary>
    [JsonIgnore] public bool Accepted => Http is HttpStatusCode.OK or HttpStatusCode.Accepted;

    /// <summary>ZATCA already holds a document with this hash: 208 from clearance, with the cleared copy, or 409 from reporting.</summary>
    [JsonIgnore] public bool Duplicate => (int)Http is 208 or 409;

    /// <summary>303: clearance is switched off, so the document goes to the reporting API instead.</summary>
    [JsonIgnore] public bool ClearanceOff => (int)Http == 303;

    /// <summary>413 to 504 mean ZATCA never received the document, so it goes again later.</summary>
    [JsonIgnore] public bool NotReceived => Http is HttpStatusCode.TooManyRequests || (int)Http >= 500;
}

/// <summary>A certificate ZATCA issued: its token, the secret that goes with it, and the request it answered.</summary>
public sealed class ZatcaCsidAnswer
{
    [JsonPropertyName("requestID")] public JsonElement RequestIdValue { get; set; }
    [JsonPropertyName("dispositionMessage")] public string? Disposition { get; set; }
    [JsonPropertyName("binarySecurityToken")] public string? Token { get; set; }
    [JsonPropertyName("secret")] public string? Secret { get; set; }
    [JsonPropertyName("errors")] public JsonElement Errors { get; set; }

    [JsonIgnore] public HttpStatusCode Http { get; set; }

    /// <summary>ZATCA sends the request ID as a number; it is kept as text.</summary>
    [JsonIgnore] public string? RequestId => RequestIdValue.ValueKind switch
    {
        JsonValueKind.Number => RequestIdValue.GetRawText(),
        JsonValueKind.String => RequestIdValue.GetString(),
        _ => null
    };

    [JsonIgnore] public bool Issued => Http is HttpStatusCode.OK && !string.IsNullOrEmpty(Token) && !string.IsNullOrEmpty(Secret);
}

/// <summary>The Fatoora API: onboarding, the compliance checks, and clearance and reporting. Every call uses the unit's own certificate.</summary>
public sealed class ZatcaApi(HttpClient http, EInvoiceEnvironment environment)
{
    private string Base => environment == EInvoiceEnvironment.Test ? ZatcaFacts.SimulationApi : ZatcaFacts.ProductionApi;

    /// <summary>The token the API's Basic login takes as its user name: base64 of the certificate's base64 text.</summary>
    public static string TokenOf(string certificateBase64) => Convert.ToBase64String(Encoding.ASCII.GetBytes(certificateBase64));

    /// <summary>Asks for the compliance certificate with the one-time code from the Fatoora portal.</summary>
    public Task<ZatcaCsidAnswer> ComplianceCsidAsync(string otp, string csrPem, CancellationToken cancellationToken) =>
        CsidAsync(HttpMethod.Post, "/compliance", null, otp, new { csr = Convert.ToBase64String(Encoding.UTF8.GetBytes(csrPem)) }, cancellationToken);

    /// <summary>Sends one sample document for the compliance checks, signed with the compliance certificate.</summary>
    public Task<ZatcaDocumentAnswer> ComplianceCheckAsync(string token, string secret, string hash, string uuid, string xml, CancellationToken cancellationToken) =>
        DocumentAsync("/compliance/invoices", token, secret, null, hash, uuid, xml, cancellationToken);

    /// <summary>Asks for the production certificate once the checks have passed.</summary>
    public Task<ZatcaCsidAnswer> ProductionCsidAsync(string complianceToken, string complianceSecret, string requestId, CancellationToken cancellationToken) =>
        CsidAsync(HttpMethod.Post, "/production/csids", (complianceToken, complianceSecret), null, new { compliance_request_id = requestId }, cancellationToken);

    /// <summary>Renews the production certificate with a new code and a request made from a new key.</summary>
    public Task<ZatcaCsidAnswer> RenewCsidAsync(string token, string secret, string otp, string csrPem, CancellationToken cancellationToken) =>
        CsidAsync(HttpMethod.Patch, "/production/csids", (token, secret), otp, new { csr = Convert.ToBase64String(Encoding.UTF8.GetBytes(csrPem)) }, cancellationToken);

    public Task<ZatcaDocumentAnswer> ClearAsync(string token, string secret, string hash, string uuid, string xml, CancellationToken cancellationToken) =>
        DocumentAsync("/invoices/clearance/single", token, secret, "1", hash, uuid, xml, cancellationToken);

    public Task<ZatcaDocumentAnswer> ReportAsync(string token, string secret, string hash, string uuid, string xml, CancellationToken cancellationToken) =>
        DocumentAsync("/invoices/reporting/single", token, secret, "0", hash, uuid, xml, cancellationToken);

    private async Task<ZatcaDocumentAnswer> DocumentAsync(string path, string token, string secret, string? clearance,
        string hash, string uuid, string xml, CancellationToken cancellationToken)
    {
        using var request = Request(HttpMethod.Post, path, (token, secret), null,
            new { invoiceHash = hash, uuid, invoice = Convert.ToBase64String(Encoding.UTF8.GetBytes(xml)) });
        if (clearance != null)
            request.Headers.TryAddWithoutValidation("Clearance-Status", clearance);
        using var response = await http.SendAsync(request, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        var answer = Read<ZatcaDocumentAnswer>(text) ?? new ZatcaDocumentAnswer();
        answer.Http = response.StatusCode;
        return answer;
    }

    private async Task<ZatcaCsidAnswer> CsidAsync(HttpMethod method, string path, (string Token, string Secret)? login, string? otp, object body,
        CancellationToken cancellationToken)
    {
        using var request = Request(method, path, login, otp, body);
        using var response = await http.SendAsync(request, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        var answer = Read<ZatcaCsidAnswer>(text) ?? new ZatcaCsidAnswer();
        answer.Http = response.StatusCode;
        if (!answer.Issued && answer.Disposition == null)
            answer.Disposition = string.IsNullOrWhiteSpace(text) ? null : text.Length > 300 ? text[..300] : text;
        return answer;
    }

    private HttpRequestMessage Request(HttpMethod method, string path, (string Token, string Secret)? login, string? otp, object body)
    {
        var request = new HttpRequestMessage(method, Base + path)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.TryAddWithoutValidation("Accept-Version", "V2");
        request.Headers.TryAddWithoutValidation("Accept-Language", "en");
        if (otp != null)
            request.Headers.TryAddWithoutValidation("OTP", otp);
        if (login is { } pair)
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes(pair.Token + ":" + pair.Secret)));
        return request;
    }

    private static T? Read<T>(string text) where T : class
    {
        try
        {
            return string.IsNullOrWhiteSpace(text) ? null : JsonSerializer.Deserialize<T>(text);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
