using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ArgoBooks.Tests.EInvoicing.Poland;

/// <summary>One request the fake KSeF received.</summary>
internal sealed record KsefCall(HttpMethod Method, string Path, string Query, string? Bearer, string? ContentType, byte[] Body)
{
    public string Text => Encoding.UTF8.GetString(Body);

    public JsonNode? Json => Body.Length == 0 ? null : JsonNode.Parse(Body);
}

/// <summary>
/// Stands in for KSeF API 2.0, answering with the sample responses in open-api.json and the ksef-docs pages. Each route answers
/// in turn from its list and keeps repeating the last answer; a test swaps any route for the status or error it is about.
/// </summary>
internal sealed class FakeKsef : HttpMessageHandler
{
    public const string AccessToken = "access-1";
    public const string RefreshToken = "refresh-1";
    public const string AuthToken = "auth-op-1";
    public const string SessionRef = "20270310-SO-2C3E6C8000-B4F4A0F1C8-1A";
    public const string InvoiceRef = "20270310-EE-31A6C8D000-2B3C4D5E6F-7A";
    public const string KsefNumber = "1234563218-20270310-0100001AF629-AF";

    private readonly List<(HttpMethod Method, string[] Pattern, Queue<Func<KsefCall, HttpResponseMessage>> Answers)> _routes = [];

    public List<KsefCall> Calls { get; } = [];

    /// <summary>The Ministry's encryption key pair, whose public half KSeF publishes.</summary>
    public RSA MinistryKey { get; } = RSA.Create(2048);

    public X509Certificate2 MinistryCertificate { get; }

    public FakeKsef()
    {
        var request = new CertificateRequest("CN=KSeF test encryption", MinistryKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        MinistryCertificate = request.CreateSelfSigned(new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2035, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var key = Convert.ToBase64String(MinistryCertificate.RawData);

        On("POST", "auth/challenge", Ok(new { challenge = "20270310-CR-1234567890-ABCDEF0123-45", timestamp = "2027-03-10T09:00:00.000Z", timestampMs = 1804669200000L }));
        On("GET", "security/public-key-certificates", Ok(new[]
        {
            new { certificate = key, certificateId = "kti-1", publicKeyId = "key-1", validFrom = "2025-01-01T00:00:00Z", validTo = "2035-01-01T00:00:00Z", usage = new[] { "KsefTokenEncryption" } },
            new { certificate = key, certificateId = "ske-1", publicKeyId = "key-2", validFrom = "2025-01-01T00:00:00Z", validTo = "2035-01-01T00:00:00Z", usage = new[] { "SymmetricKeyEncryption" } }
        }));
        var signedIn = Ok(new { referenceNumber = "20270310-AU-2A3B4C5D6E-7F8A9B0C1D-2E", authenticationToken = new { token = AuthToken, validUntil = "2030-01-01T00:00:00Z" } }, HttpStatusCode.Accepted);
        On("POST", "auth/ksef-token", signedIn);
        On("POST", "auth/xades-signature", signedIn);
        On("GET", "auth/rev2/*", AuthStatus(200, "Uwierzytelnianie zakończone sukcesem"));
        On("POST", "auth/token/redeem", Ok(new
        {
            accessToken = new { token = AccessToken, validUntil = "2030-01-01T00:00:00Z" },
            refreshToken = new { token = RefreshToken, validUntil = "2030-01-07T00:00:00Z" }
        }));
        On("POST", "auth/token/refresh", Ok(new { accessToken = new { token = "access-2", validUntil = "2030-01-01T00:00:00Z" } }));
        On("POST", "sessions/online", Ok(new { referenceNumber = SessionRef, validUntil = "2030-01-01T00:00:00Z" }, HttpStatusCode.Created));
        On("POST", "sessions/online/*/invoices", Ok(new { referenceNumber = InvoiceRef }, HttpStatusCode.Accepted));
        On("GET", "sessions/*/invoices/*", InvoiceStatus(200, "Sukces", ksefNumber: KsefNumber));
        On("GET", "sessions/*/invoices/ksef/*/upo", Xml("<Potwierdzenie xmlns=\"http://upo.schematy.mf.gov.pl/KSeF/v4-3\"><NumerKSeFDokumentu>" + KsefNumber + "</NumerKSeFDokumentu></Potwierdzenie>"));
        On("POST", "invoices/query/metadata", Ok(new { hasMore = false, isTruncated = false, permanentStorageHwmDate = "2027-03-10T08:55:00Z", invoices = Array.Empty<object>() }));
    }

    /// <summary>Replaces a route's answers; * stands for one path segment.</summary>
    public void On(string method, string path, params Func<KsefCall, HttpResponseMessage>[] answers)
    {
        var m = new HttpMethod(method);
        var pattern = path.Split('/');
        _routes.RemoveAll(r => r.Method == m && r.Pattern.SequenceEqual(pattern));
        _routes.Add((m, pattern, new Queue<Func<KsefCall, HttpResponseMessage>>(answers)));
    }

    public IEnumerable<KsefCall> To(string method, string path)
    {
        var pattern = path.Split('/');
        return Calls.Where(c => c.Method.Method == method && Matches(pattern, c.Path.Split('/')));
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        path = path.StartsWith("/v2/", StringComparison.Ordinal) ? path[4..] : path.TrimStart('/');
        var body = request.Content == null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
        var call = new KsefCall(request.Method, path, request.RequestUri.Query, request.Headers.Authorization?.Parameter, request.Content?.Headers.ContentType?.MediaType, body);
        Calls.Add(call);

        var segments = path.Split('/');
        var route = _routes.Where(r => r.Method == request.Method && Matches(r.Pattern, segments))
            .OrderBy(r => r.Pattern.Count(p => p == "*"))
            .Select(r => r.Answers)
            .FirstOrDefault();
        if (route == null || route.Count == 0)
            return Error(HttpStatusCode.NotFound, 0, "No such route in the fake KSeF: " + path)(call);
        var answer = route.Count > 1 ? route.Dequeue() : route.Peek();
        return answer(call);
    }

    private static bool Matches(string[] pattern, string[] segments) =>
        pattern.Length == segments.Length && pattern.Zip(segments).All(p => p.First == "*" || p.First == p.Second);

    /// <summary>The token KSeF received, decrypted with the Ministry's private key.</summary>
    public string DecryptedToken(KsefCall call) =>
        Encoding.UTF8.GetString(MinistryKey.Decrypt(Convert.FromBase64String(call.Json!["encryptedToken"]!.GetValue<string>()), RSAEncryptionPadding.OaepSHA256));

    /// <summary>The invoice file KSeF received, decrypted with the session's key.</summary>
    public byte[] DecryptedInvoice(KsefCall send)
    {
        var open = To("POST", "sessions/online").Last();
        var encryption = open.Json!["encryption"]!;
        var key = MinistryKey.Decrypt(Convert.FromBase64String(encryption["encryptedSymmetricKey"]!.GetValue<string>()), RSAEncryptionPadding.OaepSHA256);
        using var aes = Aes.Create();
        aes.Key = key;
        return aes.DecryptCbc(Convert.FromBase64String(send.Json!["encryptedInvoiceContent"]!.GetValue<string>()), Convert.FromBase64String(encryption["initializationVector"]!.GetValue<string>()));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            MinistryKey.Dispose();
            MinistryCertificate.Dispose();
        }
        base.Dispose(disposing);
    }

    public static Func<KsefCall, HttpResponseMessage> Ok(object body, HttpStatusCode status = HttpStatusCode.OK) =>
        _ => new HttpResponseMessage(status) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };

    public static Func<KsefCall, HttpResponseMessage> Xml(string xml) =>
        _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(xml, Encoding.UTF8, "application/xml") };

    public static Func<KsefCall, HttpResponseMessage> Bytes(byte[] content) =>
        _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(content) };

    public static Func<KsefCall, HttpResponseMessage> AuthStatus(int code, string description, params string[] details) =>
        Ok(new { startDate = "2027-03-10T09:00:00Z", authenticationMethod = "Token", status = new { code, description, details } });

    public static Func<KsefCall, HttpResponseMessage> InvoiceStatus(int code, string description, string[]? details = null, string? ksefNumber = null, object? extensions = null) =>
        Ok(new
        {
            ordinalNumber = 1,
            invoiceNumber = "FV/2027/03/12",
            ksefNumber,
            referenceNumber = InvoiceRef,
            invoiceHash = "hash",
            acquisitionDate = ksefNumber == null ? null : "2027-03-10T09:00:05.123Z",
            invoicingDate = "2027-03-10T09:00:01Z",
            status = new { code, description, details = details ?? [], extensions }
        });

    /// <summary>An error in the problem-details form KSeF uses when asked with X-Error-Format.</summary>
    public static Func<KsefCall, HttpResponseMessage> Error(HttpStatusCode status, int code, string description, params string[] details) =>
        _ => new HttpResponseMessage(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                title = status.ToString(),
                status = (int)status,
                detail = description,
                errors = code == 0 ? Array.Empty<object>() : [new { code, description, details }],
                instance = "/v2/x",
                timestamp = "2027-03-10T09:00:00Z"
            }), Encoding.UTF8, "application/problem+json")
        };

    /// <summary>An error in KSeF's older exception form.</summary>
    public static Func<KsefCall, HttpResponseMessage> LegacyError(HttpStatusCode status, int code, string description, params string[] details) =>
        _ => new HttpResponseMessage(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                exception = new
                {
                    exceptionDetailList = new[] { new { exceptionCode = code, exceptionDescription = description, details } },
                    referenceNumber = "x",
                    serviceCode = "x",
                    serviceCtx = "srvTEMFA",
                    serviceName = "x",
                    timestamp = "2027-03-10T09:00:00Z"
                }
            }), Encoding.UTF8, "application/json")
        };

    public static Func<KsefCall, HttpResponseMessage> Unreachable() => _ => throw new HttpRequestException("No route to host api-test.ksef.mf.gov.pl");
}
