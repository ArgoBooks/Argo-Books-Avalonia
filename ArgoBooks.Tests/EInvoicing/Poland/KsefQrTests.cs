using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using ArgoBooks.Core.EInvoicing.Poland;
using ArgoBooks.Core.EInvoicing.Poland.Ksef;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Poland;

/// <summary>The NIP check digit, the KSeF addresses and the two verification codes printed on Polish invoices.</summary>
public class KsefQrTests
{
    // The example hash in kody-qr.md, as Base64URL.
    private const string DocumentedHash = "UtQp9Gpc51y-u3xApZjIjgkpZ01js-J8KflSPW8WzIE";

    private static string Base64(string base64Url)
    {
        var text = base64Url.Replace('-', '+').Replace('_', '/');
        return text + new string('=', (4 - text.Length % 4) % 4);
    }

    [Theory]
    [InlineData("1234563218", true)]
    [InlineData("PL 123-456-32-18", true)]
    [InlineData("9876543210", true)]
    [InlineData("5265877635", true)]
    [InlineData("1234563219", false)]
    [InlineData("0234563218", false)]
    [InlineData("123456321", false)]
    [InlineData("12345632189", false)]
    [InlineData("DE123456789", false)]
    [InlineData(null, false)]
    public void Nip_IsCheckedByItsCheckDigit(string? nip, bool valid) => Assert.Equal(valid, PolishNip.IsValid(nip));

    [Fact]
    public void Nip_IsCleanedAndFormatted()
    {
        Assert.Equal("1234563218", PolishNip.Clean("PL123.456.32.18"));
        Assert.Null(PolishNip.Clean("ABC1234563218"));
        Assert.Equal("123-456-32-18", PolishNip.Format("1234563218"));
    }

    [Fact]
    public void InvoiceCode_MatchesTheDocumentedExample()
    {
        var url = KsefQr.InvoiceUrl(KsefSystem.Test, "1111111111", new DateOnly(2026, 2, 1), Base64(DocumentedHash));

        Assert.Equal("https://qr-test.ksef.mf.gov.pl/invoice/1111111111/01-02-2026/UtQp9Gpc51y-u3xApZjIjgkpZ01js-J8KflSPW8WzIE", url);
    }

    [Fact]
    public void FileHash_IsTheSha256OfTheFile()
    {
        var file = Encoding.UTF8.GetBytes("<Faktura/>");
        Assert.Equal(Convert.ToBase64String(SHA256.HashData(file)), KsefQr.FileHash(file));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CertificateCode_IsSignedOverTheAddressWithoutHttps(bool ecdsa)
    {
        using var certificate = PolandTestData.Seal("1111111111", ecdsa);
        var url = KsefQr.CertificateUrl(KsefSystem.Test, "1111111111", "1111111111", certificate, Base64(DocumentedHash));

        var prefix = $"https://qr-test.ksef.mf.gov.pl/certificate/Nip/1111111111/1111111111/{certificate.SerialNumber}/{DocumentedHash}/";
        Assert.StartsWith(prefix, url);
        var signed = Encoding.UTF8.GetBytes(prefix[8..^1]);
        var signature = Convert.FromBase64String(Base64(url[prefix.Length..]));
        if (ecdsa)
        {
            using var key = certificate.GetECDsaPublicKey()!;
            Assert.True(key.VerifyData(signed, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
        }
        else
        {
            using var key = certificate.GetRSAPublicKey()!;
            Assert.True(key.VerifyData(signed, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss));
        }
    }

    [Fact]
    public void OfflineCode_NeedsASavedOfflineCertificate()
    {
        using var certificate = PolandTestData.Seal(PolandTestData.SellerNip);
        var hash = KsefQr.FileHash("<Faktura/>"u8.ToArray());

        Assert.Null(PolandModule.OfflineQr(new EInvoiceCredentials(), KsefSystem.Test, PolandTestData.SellerNip, hash));
        var saved = new EInvoiceCredentials { KsefOfflineCertificate = PolandTestData.Pkcs12(certificate, "hasło"), KsefOfflineCertificatePassword = "hasło" };
        Assert.StartsWith("https://qr-test.ksef.mf.gov.pl/certificate/Nip/" + PolandTestData.SellerNip, PolandModule.OfflineQr(saved, KsefSystem.Test, PolandTestData.SellerNip, hash));
        saved.KsefOfflineCertificatePassword = "wrong";
        Assert.Null(PolandModule.OfflineQr(saved, KsefSystem.Test, PolandTestData.SellerNip, hash));
    }

    [Theory]
    [InlineData(EInvoiceEnvironment.Test, false, KsefSystem.Test, "https://api-test.ksef.mf.gov.pl/v2/", "https://qr-test.ksef.mf.gov.pl")]
    [InlineData(EInvoiceEnvironment.Test, true, KsefSystem.Demo, "https://api-demo.ksef.mf.gov.pl/v2/", "https://qr-demo.ksef.mf.gov.pl")]
    [InlineData(EInvoiceEnvironment.Production, true, KsefSystem.Production, "https://api.ksef.mf.gov.pl/v2/", "https://qr.ksef.mf.gov.pl")]
    public void Environment_PicksTheKsefSystem(EInvoiceEnvironment environment, bool useDemo, KsefSystem expected, string api, string qr)
    {
        var system = KsefEnvironments.For(environment, new PolandEInvoiceSettings { UseDemo = useDemo });

        Assert.Equal(expected, system);
        Assert.Equal(api, KsefEnvironments.ApiBase(system).ToString());
        Assert.Equal(qr, KsefEnvironments.QrBase(system));
    }
}
