using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using ArgoBooks.Core.EInvoicing.Settings;

namespace ArgoBooks.Core.EInvoicing.Poland.Ksef;

/// <summary>KSeF refused or didn't finish the sign-in.</summary>
public sealed class KsefSignInException(int code, string meaning, string? systemText) : Exception(systemText ?? meaning)
{
    /// <summary>The authentication status, such as 450 for a bad token, or 0 when no credentials are saved.</summary>
    public int Code { get; } = code;

    /// <summary>A plain-English sentence from <see cref="KsefProblems"/>.</summary>
    public string Meaning { get; } = meaning;

    public string? SystemText { get; } = systemText;
}

/// <summary>A company's KSeF sign-in and open session, kept in memory only so nothing more is stored than the credentials.</summary>
internal sealed class KsefConnection
{
    public SemaphoreSlim Gate { get; } = new(1, 1);
    public KsefTokenInfo? Access { get; set; }
    public KsefTokenInfo? Refresh { get; set; }
    public IReadOnlyList<KsefPublicKey>? Keys { get; set; }
    public string? Session { get; set; }
    public DateTime SessionValidUntil { get; set; }
    public byte[]? Key { get; set; }
    public byte[]? Iv { get; set; }

    public void DropSession() => (Session, Key, Iv) = (null, null, null);

    private static readonly ConditionalWeakTable<HttpClient, ConcurrentDictionary<string, KsefConnection>> Table = new();

    /// <summary>The connection for one system, company and credential, one set per HttpClient so tests never share one.</summary>
    public static KsefConnection For(HttpClient http, string key) => Table.GetValue(http, _ => new()).GetOrAdd(key, _ => new KsefConnection());
}

/// <summary>Signs in to KSeF (uwierzytelnianie.md): a challenge, then a KSeF token encrypted with the Ministry's key or an XAdES-signed request, then the access tokens.</summary>
internal static partial class KsefAuth
{
    [GeneratedRegex(@"\|exp-(\d{8})")]
    private static partial Regex TokenExpiry();

    /// <summary>When a KSeF token stops working, which newer tokens carry as exp-yyyyMMdd; null for older ones.</summary>
    public static DateTime? TokenValidUntil(string? token) =>
        token != null && TokenExpiry().Match(token) is { Success: true } match
        && DateTime.TryParseExact(match.Groups[1].Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var day)
            ? day.AddDays(1).AddTicks(-1)
            : null;

    /// <summary>The certificate a company signs in with: its saved PKCS#12 file, else the one in the Windows store with its thumbprint.</summary>
    public static X509Certificate2? Certificate(EInvoiceCredentials credentials, PolandEInvoiceSettings? settings)
    {
        if (credentials.KsefCertificate is { Length: > 0 } file)
            return X509CertificateLoader.LoadPkcs12(file, credentials.KsefCertificatePassword, X509KeyStorageFlags.EphemeralKeySet);
        if (string.IsNullOrWhiteSpace(settings?.CertificateThumbprint))
            return null;
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly);
        var found = store.Certificates.Find(X509FindType.FindByThumbprint, settings.CertificateThumbprint.Replace(" ", string.Empty), validOnly: false);
        return found.Count > 0 ? found[0] : null;
    }

    /// <summary>Whether the company signs in with a certificate rather than a token.</summary>
    public static bool UsesCertificate(EInvoiceCredentials credentials, PolandEInvoiceSettings? settings) =>
        settings?.SignIn == KsefSignIn.Certificate || (string.IsNullOrWhiteSpace(credentials.KsefToken) && (credentials.KsefCertificate != null || settings?.CertificateThumbprint != null));

    /// <summary>A key for the credential that never holds the secret itself.</summary>
    public static string Fingerprint(EInvoiceCredentials credentials, PolandEInvoiceSettings? settings)
    {
        var secret = UsesCertificate(credentials, settings)
            ? Convert.ToBase64String(credentials.KsefCertificate ?? []) + settings?.CertificateThumbprint
            : credentials.KsefToken ?? string.Empty;
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)))[..16];
    }

    /// <summary>Signs in from the start and returns the access and refresh tokens.</summary>
    public static async Task<(KsefTokenInfo Access, KsefTokenInfo Refresh)> SignInAsync(KsefClient client, KsefConnection connection, EInvoiceCredentials credentials,
        PolandEInvoiceSettings? settings, string nip, TimeProvider clock, IReadOnlyList<TimeSpan> waits, CancellationToken ct)
    {
        string reference, authenticationToken;
        if (UsesCertificate(credentials, settings))
        {
            using var certificate = Certificate(credentials, settings) ?? throw new KsefSignInException(0, KsefProblems.NoCredentials, null);
            var (challenge, _) = await client.ChallengeAsync(ct);
            var signed = KsefXadesSigner.Sign(KsefXadesSigner.AuthTokenRequest(challenge, nip), certificate, clock.GetUtcNow());
            (reference, authenticationToken) = await client.SignatureSignInAsync(signed, ct);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(credentials.KsefToken))
                throw new KsefSignInException(0, KsefProblems.NoCredentials, null);
            var (challenge, timestamp) = await client.ChallengeAsync(ct);
            var key = await PublicKeyAsync(client, connection, "KsefTokenEncryption", clock, ct);
            var encrypted = KsefCrypto.EncryptForKsef(Encoding.UTF8.GetBytes(credentials.KsefToken.Trim() + "|" + timestamp.ToString(CultureInfo.InvariantCulture)), key.Certificate);
            (reference, authenticationToken) = await client.TokenSignInAsync(challenge, nip, encrypted, key.PublicKeyId, ct);
        }

        for (var attempt = 0; ; attempt++)
        {
            var status = await client.SignInStatusAsync(reference, authenticationToken, ct);
            if (status.Code == 200)
                break;
            if (status.Code != 100)
                throw new KsefSignInException(status.Code, KsefProblems.ForAuthStatus(status.Code, status.Details), KsefProblems.SystemText(status.Description, status.Details));
            if (attempt >= waits.Count)
                throw new KsefSignInException(100, KsefProblems.AuthOther, KsefProblems.SystemText(status.Description, status.Details));
            await Task.Delay(waits[attempt], ct);
        }
        return await client.RedeemAsync(authenticationToken, ct);
    }

    /// <summary>The Ministry's current public key for the use, fetched once per connection and again when KSeF says it changed.</summary>
    public static async Task<KsefPublicKey> PublicKeyAsync(KsefClient client, KsefConnection connection, string usage, TimeProvider clock, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        connection.Keys ??= await client.PublicKeysAsync(ct);
        return connection.Keys.Where(k => k.Usage.Contains(usage) && k.ValidFrom <= now && k.ValidTo > now).OrderByDescending(k => k.ValidFrom).FirstOrDefault()
               ?? connection.Keys.FirstOrDefault(k => k.Usage.Contains(usage))
               ?? throw new KsefSignInException(500, KsefProblems.AuthOther, "KSeF published no key for " + usage + ".");
    }
}
