using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace ArgoBooks.Core.Services.Payroll.Ie.Ros;

/// <summary>Why a ROS certificate file can't be used.</summary>
public enum IeRosCertificateProblem
{
    /// <summary>No file at the path setup keeps.</summary>
    Missing,

    /// <summary>The password is wrong, or the file isn't a ROS certificate: Revenue's guide names both as the usual causes.</summary>
    Unreadable,

    /// <summary>The file holds a certificate but not the private key that signs with it.</summary>
    NoPrivateKey,

    /// <summary>The key isn't RSA, which rsa-sha512 needs.</summary>
    NotRsa,
}

public sealed class IeRosCertificateException(IeRosCertificateProblem problem, Exception? inner = null)
    : Exception("The ROS certificate can't be used: " + problem, inner)
{
    public IeRosCertificateProblem Problem { get; } = problem;
}

/// <summary>A ROS digital certificate opened from its PKCS#12 file (.p12 or .p12.bac), which signs each call to Revenue (design 6.6).</summary>
public sealed class IeRosCertificate : IDisposable
{
    /// <summary>How long before expiry the Due dates row asks for the renewed certificate.</summary>
    public const int RenewDaysBefore = 30;

    private readonly RSA _key;

    private IeRosCertificate(X509Certificate2 certificate, RSA key)
    {
        Certificate = certificate;
        _key = key;
    }

    public X509Certificate2 Certificate { get; }

    /// <summary>The whole certificate Base64 encoded, as the Signature header's keyId carries it.</summary>
    public string KeyId => IeHttpSignature.KeyId(Certificate);

    /// <summary>The certificate's last valid moment, in local time.</summary>
    public DateTime ExpiresOn => Certificate.NotAfter;

    /// <summary>The day the Due dates row asks for the renewed certificate.</summary>
    public DateTime RenewFrom => ExpiresOn.Date.AddDays(-RenewDaysBefore);

    public bool IsExpired(DateTime now) => now > ExpiresOn;

    /// <summary>The password that opens a ROS file: Base64 of the MD5 of the typed password's Latin-1 bytes (REST Web Service Integration Guide, Appendix A).</summary>
    public static string PasswordFor(string typed)
    {
        ArgumentNullException.ThrowIfNull(typed);
        return Convert.ToBase64String(MD5.HashData(Encoding.Latin1.GetBytes(typed)));
    }

    /// <summary>Opens the certificate file at the path setup keeps, with the password the user typed.</summary>
    /// <exception cref="IeRosCertificateException">The file is missing, the password is wrong, or it can't sign.</exception>
    public static IeRosCertificate Open(string path, string password)
    {
        byte[] file;
        try
        {
            file = File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new IeRosCertificateException(IeRosCertificateProblem.Missing, e);
        }
        return Open(file, password);
    }

    /// <exception cref="IeRosCertificateException">The password is wrong or the file can't sign.</exception>
    public static IeRosCertificate Open(byte[] pkcs12, string password)
    {
        X509Certificate2Collection all;
        try
        {
            all = X509CertificateLoader.LoadPkcs12Collection(pkcs12, PasswordFor(password), KeyStorage);
        }
        catch (CryptographicException e)
        {
            throw new IeRosCertificateException(IeRosCertificateProblem.Unreadable, e);
        }

        X509Certificate2? signer = all.FirstOrDefault(c => c.HasPrivateKey);
        foreach (X509Certificate2 other in all.Where(c => !ReferenceEquals(c, signer)))
            other.Dispose();
        if (signer == null)
            throw new IeRosCertificateException(IeRosCertificateProblem.NoPrivateKey);
        if (signer.GetRSAPrivateKey() is not { } key)
        {
            signer.Dispose();
            throw new IeRosCertificateException(IeRosCertificateProblem.NotRsa);
        }

        return new IeRosCertificate(signer, key);
    }

    /// <summary>The data signed with rsa-sha512: RSASSA-PKCS1-v1_5 over SHA-512.</summary>
    public byte[] Sign(byte[] data) => _key.SignData(data, HashAlgorithmName.SHA512, RSASignaturePadding.Pkcs1);

    public void Dispose()
    {
        _key.Dispose();
        Certificate.Dispose();
    }

    // The private key is kept in memory only, so nothing is written to the computer's key store; macOS has no such option and uses its default.
    private static X509KeyStorageFlags KeyStorage =>
        OperatingSystem.IsMacOS() ? X509KeyStorageFlags.DefaultKeySet : X509KeyStorageFlags.EphemeralKeySet;
}
