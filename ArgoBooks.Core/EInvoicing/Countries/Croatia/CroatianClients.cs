using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;

namespace ArgoBooks.Core.EInvoicing.Croatian;

/// <summary>A SOAP call that didn't get an answer to read, such as a timeout or a server error, which is tried again later.</summary>
public sealed class CroatianTransportException(string message, Exception? inner = null) : Exception(message, inner);

internal static class CroatianSoap
{
    public static async Task<XDocument> PostAsync(HttpClient http, string url, string action, string envelope, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(envelope, Encoding.UTF8) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("text/xml") { CharSet = "utf-8" };
        request.Headers.TryAddWithoutValidation("SOAPAction", "\"" + action + "\"");
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new CroatianTransportException(ex.Message, ex);
        }
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            if ((int)response.StatusCode >= 500 && !text.Contains("Body", StringComparison.Ordinal))
                throw new CroatianTransportException($"HTTP {(int)response.StatusCode}");
            try
            {
                return XDocument.Parse(text);
            }
            catch (System.Xml.XmlException ex)
            {
                throw new CroatianTransportException($"HTTP {(int)response.StatusCode}: the answer isn't XML", ex);
            }
        }
    }
}

/// <summary>Calls the Tax Administration's CIS: B2C fiscalisation, Fiskalizacija 2.0 records and the eIzvještavanje reports.</summary>
public sealed class CisClient(HttpClient http, EInvoiceEnvironment environment)
{
    private const string ConsumerAction = "http://e-porezna.porezna-uprava.hr/fiskalizacija/2012/services/FiskalizacijaService/racuni";
    private const string EchoAction = "http://e-porezna.porezna-uprava.hr/fiskalizacija/2012/services/FiskalizacijaService/echo";

    /// <summary>Sends a signed RacunZahtjev and reads the JIR or the errors.</summary>
    public async Task<CisAnswer> FiscaliseAsync(string signedRequest, CancellationToken cancellationToken)
    {
        var answer = await CroatianSoap.PostAsync(http, CisEndpoints.Consumer(environment), ConsumerAction, CroatianSigning.Soap(signedRequest), cancellationToken);
        return CisConsumerInvoice.ReadAnswer(answer.ToString(SaveOptions.DisableFormatting));
    }

    /// <summary>Sends a signed eFiskalizacija or eIzvještavanje SOAP message.</summary>
    public async Task<CisAnswer> RecordAsync(string signedEnvelope, CancellationToken cancellationToken)
    {
        var answer = await CroatianSoap.PostAsync(http, CisEndpoints.ERacun(environment), string.Empty, signedEnvelope, cancellationToken);
        return CisERacun.ReadAnswer(answer.ToString(SaveOptions.DisableFormatting));
    }

    public async Task<bool> EchoAsync(CancellationToken cancellationToken)
    {
        var body = new XElement(CisConsumerInvoice.Ns + "EchoRequest", new XAttribute(XNamespace.Xmlns + "tns", CisConsumerInvoice.Ns), "Argo Books");
        var answer = await CroatianSoap.PostAsync(http, CisEndpoints.Consumer(environment), EchoAction,
            CroatianSigning.Soap(body.ToString(SaveOptions.DisableFormatting)), cancellationToken);
        return answer.Descendants(CisConsumerInvoice.Ns + "EchoResponse").Any();
    }
}

/// <summary>Calls FINA e-Račun's web services with the business's application certificate, over two-way TLS with WS-Security signed messages.</summary>
public sealed class FinaClient
{
    private static readonly ConcurrentDictionary<string, HttpClient> TlsClients = new();
    private readonly HttpClient _http;
    private readonly string _base;
    private readonly X509Certificate2 _certificate;
    private readonly TimeProvider _clock;

    private FinaClient(HttpClient http, string baseAddress, X509Certificate2 certificate, TimeProvider clock)
    {
        _http = http;
        _base = baseAddress;
        _certificate = certificate;
        _clock = clock;
    }

    /// <summary>The web service host FINA gave the business, or null when none is set or it isn't an https address.</summary>
    public static string? BaseAddress(CroatiaEInvoiceSettings? settings) =>
        Uri.TryCreate(settings?.FinaAddress?.Trim(), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            ? uri.GetLeftPart(UriPartial.Path).TrimEnd('/')
            : null;

    /// <summary>A client for the route's company, or null when the FINA certificate or address is missing.</summary>
    public static FinaClient? For(EInvoiceRouteContext context, X509Certificate2? certificate)
    {
        if (certificate == null || BaseAddress(context.Settings as CroatiaEInvoiceSettings) is not { } address)
            return null;
        var http = ReferenceEquals(context.Http, EInvoiceRouteContext.SharedHttp) ? TwoWayTls(context.Credentials, certificate.Thumbprint) : context.Http;
        return new FinaClient(http, address, certificate, context.Clock);
    }

    // FINA asks for the application certificate during the TLS handshake, so the shared client, which has none, can't be used.
    private static HttpClient TwoWayTls(EInvoiceCredentials credentials, string thumbprint) => TlsClients.GetOrAdd(thumbprint, _ =>
    {
        // Windows can only present a key during the handshake when it is kept in the user's key store.
        var flags = OperatingSystem.IsWindows() ? X509KeyStorageFlags.UserKeySet : X509KeyStorageFlags.DefaultKeySet;
        var tls = X509CertificateLoader.LoadPkcs12(credentials.FinaCertificate!, credentials.FinaCertificatePassword, flags);
        var handler = new SocketsHttpHandler();
        handler.SslOptions.ClientCertificates = [tls];
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };
    });

    private Task<XDocument> CallAsync(string service, string action, string body, CancellationToken cancellationToken) =>
        CroatianSoap.PostAsync(_http, _base + "/" + service, action, CroatianSigning.SoapWithSecurity(body, _certificate, _clock.GetUtcNow()), cancellationToken);

    private const string SendService = "SendB2BOutgoingInvoicePKIWebService";
    private const string SyncService = "B2BFinaInvoiceWebService";

    public Task<XDocument> EchoAsync(string oib, CancellationToken ct) => CallAsync(SendService, FinaMessages.EchoAction, FinaMessages.EchoMessage(oib), ct);

    public Task<XDocument> SendAsync(string oib, string number, string buyerId, byte[] ubl, bool creditNote, CancellationToken ct) =>
        CallAsync(SendService, FinaMessages.SendAction, FinaMessages.SendMessage(oib, number, buyerId, ubl, creditNote), ct);

    public Task<XDocument> StatusAsync(string oib, string number, int year, CancellationToken ct) =>
        CallAsync(SendService, FinaMessages.StatusAction, FinaMessages.StatusMessage(oib, number, year), ct);

    public Task<XDocument> IncomingListAsync(string oib, CancellationToken ct) => CallAsync(SyncService, FinaMessages.ListAction, FinaMessages.ListMessage(oib), ct);

    public Task<XDocument> IncomingAsync(string oib, long invoiceId, CancellationToken ct) =>
        CallAsync(SyncService, FinaMessages.GetAction, FinaMessages.GetMessage(oib, invoiceId), ct);

    public Task<XDocument> ChangeIncomingAsync(string oib, long invoiceId, string status, string? reasonCode, string? note, CancellationToken ct) =>
        CallAsync(SyncService, FinaMessages.ChangeAction, FinaMessages.ChangeMessage(oib, invoiceId, status, reasonCode, note), ct);
}
