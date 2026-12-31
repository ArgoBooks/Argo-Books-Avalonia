using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;

namespace ArgoBooks.Core.EInvoicing.Romanian;

/// <summary>Where Argo finds the business's qualified certificate, whose private key stays on its token.</summary>
public interface IAnafCertificateStore
{
    /// <summary>True where the system's store hands a token's certificate to a TLS connection: Windows and macOS. Linux keeps the SPV upload.</summary>
    bool IsSupported { get; }

    IReadOnlyList<EInvoiceCertificateInfo> List();

    /// <summary>The certificate with its private key, or null when its token isn't plugged in.</summary>
    X509Certificate2? Find(string thumbprint);
}

/// <summary>Makes the HTTP client that presents the certificate to ANAF's certificate host.</summary>
public delegate HttpClient AnafCertificateClient(X509Certificate2 certificate, EInvoiceRouteContext context);

/// <summary>The computer's own certificate store, and the clients that present a certificate from it.</summary>
public static class AnafCertificates
{
    public static bool Supported => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    public static IAnafCertificateStore System { get; } = new SystemStore();

    // One client per certificate keeps its TLS session, so the token asks for its PIN once rather than on every call.
    private static readonly ConcurrentDictionary<string, HttpClient> Clients = new(StringComparer.OrdinalIgnoreCase);

    public static HttpClient ClientFor(X509Certificate2 certificate, EInvoiceRouteContext context) =>
        Clients.GetOrAdd(certificate.Thumbprint, _ => new HttpClient(new SocketsHttpHandler
        {
            SslOptions = { ClientCertificates = new X509CertificateCollection { certificate } },
            CookieContainer = new CookieContainer(),
            PooledConnectionLifetime = TimeSpan.FromMinutes(30)
        }) { Timeout = TimeSpan.FromSeconds(120) });

    /// <summary>Drops the client for a certificate after a failed call, so the next one connects afresh, such as after the token is plugged in again.</summary>
    public static void Forget(string thumbprint)
    {
        if (Clients.TryRemove(thumbprint, out var client))
            client.Dispose();
    }

    private sealed class SystemStore : IAnafCertificateStore
    {
        public bool IsSupported => Supported;

        public IReadOnlyList<EInvoiceCertificateInfo> List() => Supported ? EInvoiceCertificates.InStore() : [];

        public X509Certificate2? Find(string thumbprint)
        {
            if (!Supported || string.IsNullOrWhiteSpace(thumbprint))
                return null;
            try
            {
                using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
                store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
                X509Certificate2? chosen = null;
                foreach (var certificate in store.Certificates)
                {
                    if (chosen == null && certificate.HasPrivateKey && string.Equals(certificate.Thumbprint, thumbprint.Trim(), StringComparison.OrdinalIgnoreCase))
                        chosen = certificate;
                    else
                        certificate.Dispose();
                }
                return chosen;
            }
            catch (Exception ex) when (ex is CryptographicException or PlatformNotSupportedException)
            {
                return null;
            }
        }
    }
}
