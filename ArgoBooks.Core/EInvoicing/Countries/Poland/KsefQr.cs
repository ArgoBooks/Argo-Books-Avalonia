using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using ArgoBooks.Core.EInvoicing.Poland.Ksef;

namespace ArgoBooks.Core.EInvoicing.Poland;

/// <summary>
/// The two KSeF verification codes (kody-qr.md): QR code I links to the invoice by seller, issue date and file hash; QR code II,
/// for an invoice issued offline, also carries the offline certificate and its signature over the link.
/// </summary>
public static class KsefQr
{
    /// <summary>The label printed under QR code I while the invoice has no KSeF number yet, and under QR code II.</summary>
    public const string OfflineLabel = "OFFLINE";
    public const string CertificateLabel = "CERTYFIKAT";

    public static string FileHash(byte[] file) => Convert.ToBase64String(SHA256.HashData(file));

    /// <summary>QR code I: {base}/invoice/{seller NIP}/{P_1 as dd-MM-yyyy}/{SHA-256 of the file, Base64URL}.</summary>
    public static string InvoiceUrl(KsefSystem system, string sellerNip, DateOnly issueDate, string fileHashBase64) =>
        $"{KsefEnvironments.QrBase(system)}/invoice/{sellerNip}/{issueDate.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture)}/{Base64Url(Convert.FromBase64String(fileHashBase64))}";

    /// <summary>
    /// QR code II: {base}/certificate/Nip/{context NIP}/{seller NIP}/{certificate serial}/{file hash}/{signature}, signed over the link
    /// without https:// with RSASSA-PSS SHA-256 or ECDSA P-256 SHA-256, as the offline certificate's key is.
    /// </summary>
    public static string CertificateUrl(KsefSystem system, string contextNip, string sellerNip, X509Certificate2 offlineCertificate, string fileHashBase64)
    {
        var path = $"{KsefEnvironments.QrBase(system)}/certificate/Nip/{contextNip}/{sellerNip}/{offlineCertificate.SerialNumber}/{Base64Url(Convert.FromBase64String(fileHashBase64))}";
        var signed = Encoding.UTF8.GetBytes(path.Replace("https://", string.Empty, StringComparison.Ordinal));
        byte[] signature;
        using (var rsa = offlineCertificate.GetRSAPrivateKey())
        using (var ecdsa = rsa == null ? offlineCertificate.GetECDsaPrivateKey() : null)
        {
            if (rsa != null)
                signature = rsa.SignData(signed, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
            else if (ecdsa != null)
                signature = ecdsa.SignData(signed, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            else
                throw new CryptographicException("The offline certificate has no private key to sign QR code II with.");
        }
        return path + "/" + Base64Url(signature);
    }

    public static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
