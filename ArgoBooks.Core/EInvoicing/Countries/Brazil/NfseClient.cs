using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;

namespace ArgoBooks.Core.EInvoicing.Brazilian;

/// <summary>A call that got no answer to read, such as a timeout or a server error, which is tried again later.</summary>
public sealed class NfseTransportException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>One rule the Sefin Nacional applied, with its code (such as E0015) and its own words.</summary>
public sealed record NfseMessage(string Code, string Text, string? Detail);

/// <summary>What the Sefin Nacional answered: the HTTP status, the XML it carried unpacked, the access key and its errors and alerts.</summary>
public sealed record NfseAnswer(HttpStatusCode Status, string? Xml, string? Key, IReadOnlyList<NfseMessage> Errors, IReadOnlyList<NfseMessage> Alerts, JsonObject? Body)
{
    public bool Ok => (int)Status is >= 200 and < 300 && Errors.Count == 0;
}

/// <summary>
/// Calls the Sefin Nacional's REST API over mutual TLS with the business's own ICP-Brasil certificate. Documents travel as XML,
/// gzipped and base64 encoded inside JSON, as the integration manual describes.
/// </summary>
public sealed class NfseClient
{
    public const string LiveAddress = "https://sefin.nfse.gov.br/v2/";
    public const string TestAddress = "https://sefin.producaorestrita.nfse.gov.br/SefinNacional/";

    /// <summary>The JSON field that carries the DPS on POST /nfse.</summary>
    public const string DpsField = "dpsXmlGZipB64";

    /// <summary>The JSON field that carries the event request on POST /nfse/{key}/eventos.</summary>
    public const string EventField = "pedidoRegistroEventoXmlGZipB64";

    private static readonly ConcurrentDictionary<string, HttpClient> TlsClients = new();
    private readonly HttpClient _http;
    private readonly string _address;

    private NfseClient(HttpClient http, string address)
    {
        _http = http;
        _address = address;
    }

    public static string Address(EInvoiceEnvironment environment) => environment == EInvoiceEnvironment.Production ? LiveAddress : TestAddress;

    /// <summary>The e-CNPJ certificate Argo signs and connects with, or null when it is missing or its password is wrong.</summary>
    public static EInvoiceCertificateInfo? Certificate(EInvoiceCredentials? credentials) =>
        credentials?.IcpCertificate is { Length: > 0 } file ? EInvoiceCertificates.Read(file, credentials.IcpCertificatePassword) : null;

    /// <summary>A client for the route's company in an environment, or null when its certificate can't be read.</summary>
    public static NfseClient? For(EInvoiceRouteContext context, EInvoiceEnvironment? environment = null)
    {
        if (Certificate(context.Credentials) is not { } certificate)
            return null;
        var http = ReferenceEquals(context.Http, EInvoiceRouteContext.SharedHttp) ? TwoWayTls(context.Credentials, certificate.Thumbprint) : context.Http;
        return new NfseClient(http, Address(environment ?? context.Settings.Environment));
    }

    // The Sefin Nacional asks for the certificate during the TLS handshake, so the shared client, which has none, can't be used.
    private static HttpClient TwoWayTls(EInvoiceCredentials credentials, string thumbprint) => TlsClients.GetOrAdd(thumbprint, _ =>
    {
        // Windows can only present a key during the handshake when it is kept in the user's key store.
        var flags = OperatingSystem.IsWindows() ? X509KeyStorageFlags.UserKeySet : X509KeyStorageFlags.DefaultKeySet;
        var tls = X509CertificateLoader.LoadPkcs12(credentials.IcpCertificate!, credentials.IcpCertificatePassword, flags);
        var handler = new SocketsHttpHandler();
        handler.SslOptions.ClientCertificates = [tls];
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };
    });

    /// <summary>Sends a signed DPS to POST /nfse.</summary>
    public Task<NfseAnswer> SendDpsAsync(string signedXml, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, "nfse", new JsonObject { [DpsField] = Pack(signedXml) }, cancellationToken);

    /// <summary>Sends a signed event request, such as a cancellation, to POST /nfse/{key}/eventos.</summary>
    public Task<NfseAnswer> SendEventAsync(string key, string signedXml, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, $"nfse/{key}/eventos", new JsonObject { [EventField] = Pack(signedXml) }, cancellationToken);

    /// <summary>The NFS-e with an access key, from GET /nfse/{key}.</summary>
    public Task<NfseAnswer> NfseAsync(string key, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Get, $"nfse/{key}", null, cancellationToken);

    /// <summary>An event registered on an NFS-e, such as its cancellation (101101), from GET /nfse/{key}/eventos/{type}.</summary>
    public Task<NfseAnswer> EventAsync(string key, string type, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Get, $"nfse/{key}/eventos/{type}", null, cancellationToken);

    /// <summary>The access key of the NFS-e made from a DPS, from GET /dps/{id}, after a send that got no answer.</summary>
    public Task<NfseAnswer> DpsAsync(string dpsId, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Get, $"dps/{dpsId}", null, cancellationToken);

    /// <summary>The city's agreement with the national system, from GET /parametros_municipais/{city}/convenio.</summary>
    public Task<NfseAnswer> AgreementAsync(string city, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Get, $"parametros_municipais/{city}/convenio", null, cancellationToken);

    private async Task<NfseAnswer> SendAsync(HttpMethod method, string path, JsonObject? body, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, _address + path);
        if (body != null)
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new NfseTransportException(ex.Message, ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new NfseTransportException("The Sefin Nacional didn't answer in time.", ex);
        }
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            if ((int)response.StatusCode >= 500 || response.StatusCode == HttpStatusCode.TooManyRequests)
                throw new NfseTransportException($"HTTP {(int)response.StatusCode}");
            return Read(response.StatusCode, text);
        }
    }

    /// <summary>Reads an answer's JSON, whatever the case of its field names, since the layout's swagger is not public.</summary>
    public static NfseAnswer Read(HttpStatusCode status, string text)
    {
        JsonObject? json = null;
        try
        {
            json = JsonNode.Parse(text) as JsonObject;
        }
        catch (JsonException)
        {
        }
        if (json == null)
        {
            var errors = (int)status >= 400 ? new[] { new NfseMessage($"HTTP {(int)status}", text.Length > 300 ? text[..300] : text, null) } : [];
            return new NfseAnswer(status, null, null, errors, [], null);
        }
        var packed = Field(json, "nfseXmlGZipB64") ?? Field(json, "eventoXmlGZipB64") ?? Field(json, "xmlGZipB64");
        return new NfseAnswer(status, packed is { } p ? Unpack(p) : null, Field(json, "chaveAcesso"), Messages(json, "erros", "erro"), Messages(json, "alertas"), json);
    }

    /// <summary>Gzips and base64 encodes a document for the JSON body.</summary>
    public static string Pack(string xml)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
            gzip.Write(new UTF8Encoding(false).GetBytes(xml));
        return Convert.ToBase64String(output.ToArray());
    }

    public static string? Unpack(string packed)
    {
        try
        {
            using var input = new GZipStream(new MemoryStream(Convert.FromBase64String(packed)), CompressionMode.Decompress);
            using var reader = new StreamReader(input, Encoding.UTF8);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is FormatException or InvalidDataException)
        {
            return null;
        }
    }

    private static JsonNode? Node(JsonObject json, string name) =>
        json.FirstOrDefault(p => string.Equals(p.Key, name, StringComparison.OrdinalIgnoreCase)).Value;

    public static string? Field(JsonObject json, string name) => Node(json, name) is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static IReadOnlyList<NfseMessage> Messages(JsonObject json, params string[] names)
    {
        var list = new List<NfseMessage>();
        foreach (var name in names)
        {
            var node = Node(json, name);
            IEnumerable<JsonObject> items = node is JsonArray array ? array.OfType<JsonObject>() : node is JsonObject single ? [single] : [];
            foreach (var item in items)
            {
                var code = Field(item, "Codigo") ?? Node(item, "Codigo")?.ToString() ?? string.Empty;
                list.Add(new NfseMessage(code, Field(item, "Descricao") ?? string.Empty, Field(item, "Complemento")));
            }
        }
        return list;
    }
}
