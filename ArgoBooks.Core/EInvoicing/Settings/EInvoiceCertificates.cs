using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace ArgoBooks.Core.EInvoicing.Settings;

/// <summary>A signing certificate as the settings page shows it, without its private key.</summary>
public sealed record EInvoiceCertificateInfo(string Thumbprint, string Name, string Issuer, DateTime ValidTo);

/// <summary>Reads the name and dates of the certificates a company signs its e-invoices with.</summary>
public static class EInvoiceCertificates
{
    /// <summary>The certificate in a .p12 or .pfx file, or null when the password is wrong or the file holds none.</summary>
    public static EInvoiceCertificateInfo? Read(byte[] file, string? password)
    {
        try
        {
            // macOS cannot load a key that is never written to its keychain.
            var flags = OperatingSystem.IsMacOS() ? X509KeyStorageFlags.DefaultKeySet : X509KeyStorageFlags.EphemeralKeySet;
            using var certificate = X509CertificateLoader.LoadPkcs12(file, password, flags);
            return Describe(certificate);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    /// <summary>The certificates in the user's own store that hold a private key and have not expired, such as one on a plugged in token.</summary>
    public static IReadOnlyList<EInvoiceCertificateInfo> InStore()
    {
        try
        {
            using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
            store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
            var found = store.Certificates;
            var list = found.Where(c => c.HasPrivateKey && c.NotAfter > DateTime.Now).Select(Describe).OrderBy(c => c.Name).ToList();
            foreach (var certificate in found)
                certificate.Dispose();
            return list;
        }
        catch (Exception ex) when (ex is CryptographicException or PlatformNotSupportedException)
        {
            return [];
        }
    }

    private static EInvoiceCertificateInfo Describe(X509Certificate2 certificate) => new(
        certificate.Thumbprint,
        certificate.GetNameInfo(X509NameType.SimpleName, false),
        certificate.GetNameInfo(X509NameType.SimpleName, true),
        certificate.NotAfter);
}
