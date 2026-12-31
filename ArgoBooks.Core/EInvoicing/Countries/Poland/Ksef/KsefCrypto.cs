using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace ArgoBooks.Core.EInvoicing.Poland.Ksef;

/// <summary>The encryption KSeF asks for (bezpieczenstwo): RSA-OAEP with SHA-256 under the Ministry's public key, and AES-256-CBC with PKCS#7 for invoices.</summary>
internal static class KsefCrypto
{
    public static byte[] EncryptForKsef(byte[] data, byte[] publicKeyCertificate)
    {
        using var certificate = X509CertificateLoader.LoadCertificate(publicKeyCertificate);
        using var rsa = certificate.GetRSAPublicKey() ?? throw new CryptographicException("KSeF's public key certificate has no RSA key.");
        return rsa.Encrypt(data, RSAEncryptionPadding.OaepSHA256);
    }

    public static byte[] EncryptInvoice(byte[] invoice, byte[] key, byte[] iv)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        return aes.EncryptCbc(invoice, iv, PaddingMode.PKCS7);
    }

    public static byte[] DecryptInvoice(byte[] encrypted, byte[] key, byte[] iv)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        return aes.DecryptCbc(encrypted, iv, PaddingMode.PKCS7);
    }
}
