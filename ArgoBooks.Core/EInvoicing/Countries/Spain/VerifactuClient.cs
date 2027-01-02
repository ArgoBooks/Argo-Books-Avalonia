using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Platform;

namespace ArgoBooks.Core.EInvoicing.Spanish;

/// <summary>A send that got no answer to read, such as a timeout or a server error, which is tried again later.</summary>
public sealed class VerifactuTransportException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The number that tells this computer's copy of Argo apart from any other installation the business uses (NumeroInstalacion).</summary>
public static class VerifactuInstallation
{
    private static string? _computer;

    /// <summary>The number set in the company's settings, or one made from this computer's identity so each computer sends its own.</summary>
    public static string Number(SpainEInvoiceSettings? settings) =>
        settings?.InstallationNumber is { Length: > 0 } set ? set : _computer ??= FromComputer();

    private static string FromComputer()
    {
        string id;
        try
        {
            id = PlatformServiceFactory.GetPlatformService().GetMachineId();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException or InvalidOperationException)
        {
            id = Environment.MachineName;
        }
        return "AB-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..12];
    }
}

/// <summary>Calls the AEAT's VERI*FACTU web service over TLS with the business's own electronic certificate, as the AEAT's SOAP 1.1 description asks.</summary>
public sealed class VerifactuClient
{
    public const string LiveAddress = "https://www1.agenciatributaria.gob.es/wlpl/TIKE-CONT/ws/SistemaFacturacion/VerifactuSOAP";
    public const string TestAddress = "https://prewww1.aeat.es/wlpl/TIKE-CONT/ws/SistemaFacturacion/VerifactuSOAP";

    private static readonly ConcurrentDictionary<string, HttpClient> TlsClients = new();
    private readonly HttpClient _http;
    private readonly string _address;

    private VerifactuClient(HttpClient http, string address)
    {
        _http = http;
        _address = address;
    }

    public static string Address(EInvoiceEnvironment environment) => environment == EInvoiceEnvironment.Production ? LiveAddress : TestAddress;

    /// <summary>The certificate Argo signs in to the AEAT with, or null when it is missing or its password is wrong.</summary>
    public static EInvoiceCertificateInfo? Certificate(EInvoiceCredentials? credentials) =>
        credentials?.AeatCertificate is { Length: > 0 } file ? EInvoiceCertificates.Read(file, credentials.AeatCertificatePassword) : null;

    /// <summary>A client for the route's company, or null when its certificate can't be read.</summary>
    public static VerifactuClient? For(EInvoiceRouteContext context)
    {
        if (Certificate(context.Credentials) is not { } certificate)
            return null;
        var http = ReferenceEquals(context.Http, EInvoiceRouteContext.SharedHttp) ? TwoWayTls(context.Credentials, certificate.Thumbprint) : context.Http;
        return new VerifactuClient(http, Address(context.Settings.Environment));
    }

    // The AEAT asks for the certificate during the TLS handshake, so the shared client, which has none, can't be used.
    private static HttpClient TwoWayTls(EInvoiceCredentials credentials, string thumbprint) => TlsClients.GetOrAdd(thumbprint, _ =>
    {
        // Windows can only present a key during the handshake when it is kept in the user's key store.
        var flags = OperatingSystem.IsWindows() ? X509KeyStorageFlags.UserKeySet : X509KeyStorageFlags.DefaultKeySet;
        var tls = X509CertificateLoader.LoadPkcs12(credentials.AeatCertificate!, credentials.AeatCertificatePassword, flags);
        var handler = new SocketsHttpHandler();
        handler.SslOptions.ClientCertificates = [tls];
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };
    });

    /// <summary>Posts a SOAP message and returns the answer, which may be a fault; throws <see cref="VerifactuTransportException"/> when none came.</summary>
    public async Task<XDocument> PostAsync(XDocument envelope, CancellationToken cancellationToken)
    {
        var body = envelope.Declaration + envelope.ToString(SaveOptions.DisableFormatting);
        using var request = new HttpRequestMessage(HttpMethod.Post, _address) { Content = new StringContent(body, Encoding.UTF8) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("text/xml") { CharSet = "utf-8" };
        request.Headers.TryAddWithoutValidation("SOAPAction", "\"\"");
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new VerifactuTransportException(ex.Message, ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new VerifactuTransportException("The AEAT didn't answer in time.", ex);
        }
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            try
            {
                return XDocument.Parse(text);
            }
            catch (System.Xml.XmlException ex)
            {
                throw new VerifactuTransportException($"HTTP {(int)response.StatusCode}: the answer isn't XML", ex);
            }
        }
    }
}
