using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using ArgoBooks.Core.Services.Payroll.Ie.Ros;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie.Ros;

/// <summary>HTTP Signatures as Revenue's REST Web Service Integration Guide (4.1) and its sample HTTP messages build them.</summary>
public class IeHttpSignatureTests
{
    private static readonly DateTimeOffset SampleTime = new(2018, 5, 28, 16, 32, 44, TimeSpan.Zero);

    private const string SampleUrl = "https://softwaretest.ros.ie/paye-employers/v1/rest/payroll/8000075FH/2018/Payroll1/submission01?softwareUsed=SOftwareABC&softwareVersion=1.0.0";

    /// <summary>The header's value as it goes on the wire.</summary>
    private static string Header(HttpRequestMessage request, string name) => string.Join(", ", request.Headers.NonValidated[name]);

    [Fact]
    public void TheDigestIsTheBase64OfTheSha512OfTheBodyAsRevenuesSampleHasIt()
    {
        Assert.Equal(RevenueSamples.SampleDigest, IeHttpSignature.Digest(Encoding.UTF8.GetBytes(RevenueSamples.SampleBody)));
    }

    [Fact]
    public void TheDateIsGmtInTheFormRevenuesSampleUses()
    {
        Assert.Equal("Mon, 28 May 2018 16:32:44 GMT", IeHttpSignature.Date(SampleTime));
        Assert.Equal("Mon, 28 May 2018 16:32:44 GMT", IeHttpSignature.Date(SampleTime.ToOffset(TimeSpan.FromHours(1))));
    }

    [Fact]
    public void TheRequestTargetIsTheLowerCaseMethodThePathAndTheQuery()
    {
        Assert.Equal(
            "post /paye-employers/v1/rest/payroll/8000075FH/2018/Payroll1/submission01?softwareUsed=SOftwareABC&softwareVersion=1.0.0",
            IeHttpSignature.RequestTarget(HttpMethod.Post, new Uri(SampleUrl)));
        Assert.Equal(
            "get /paye-employers/v1/rest/handshake?softwareUsed=Argo%20Books&softwareVersion=2.0.28",
            IeHttpSignature.RequestTarget(HttpMethod.Get, new Uri("https://www.ros.ie/paye-employers/v1/rest/handshake?softwareUsed=Argo%20Books&softwareVersion=2.0.28")));
    }

    [Fact]
    public void TheSigningStringPutsEachHeaderOnItsOwnLineAsTheMethodOverrideSampleHasIt()
    {
        string signing = IeHttpSignature.SigningString(
        [
            new("(request-target)", "post /paye-employers/v1/rest/rpn/8000075FH/2018?softwareUsed=softwareABC&softwareVersion=1.0.0"),
            new("host", "softwaretest.ros.ie"),
            new("x-date", " Mon, 28 May 2018 16:32:44 GMT "),
            new("Digest", "KdQDkUyVUpSURIIoV9BhsW883Lq8rzMMdQtPYVK1jfXt83PCkwS0Sf1ti2NJQvAhI5RhrYvxzJN8zk4kvecXlQ=="),
            new("content-type", "application/x-www-form-urlencoded"),
            new("x-http-method-override", "GET"),
        ]);

        Assert.Equal(
            "(request-target): post /paye-employers/v1/rest/rpn/8000075FH/2018?softwareUsed=softwareABC&softwareVersion=1.0.0\n" +
            "host: softwaretest.ros.ie\n" +
            "x-date: Mon, 28 May 2018 16:32:44 GMT\n" +
            "digest: KdQDkUyVUpSURIIoV9BhsW883Lq8rzMMdQtPYVK1jfXt83PCkwS0Sf1ti2NJQvAhI5RhrYvxzJN8zk4kvecXlQ==\n" +
            "content-type: application/x-www-form-urlencoded\n" +
            "x-http-method-override: GET",
            signing);
    }

    [Fact]
    public void SigningRevenuesSamplePostAddsTheDateHostAndDigestAndSignsThemInOrder()
    {
        using IeRosCertificate certificate = IeRosTestKit.Certificate();
        using var request = new HttpRequestMessage(HttpMethod.Post, SampleUrl);
        byte[] body = Encoding.UTF8.GetBytes(RevenueSamples.SampleBody);

        string signing = IeHttpSignature.Sign(request, body, certificate, SampleTime);

        Assert.Equal(
            "(request-target): post /paye-employers/v1/rest/payroll/8000075FH/2018/Payroll1/submission01?softwareUsed=SOftwareABC&softwareVersion=1.0.0\n" +
            "host: softwaretest.ros.ie\n" +
            "date: Mon, 28 May 2018 16:32:44 GMT\n" +
            "digest: " + RevenueSamples.SampleDigest,
            signing);
        Assert.Equal("Mon, 28 May 2018 16:32:44 GMT", Header(request, "Date"));
        Assert.Equal("softwaretest.ros.ie", Header(request, "Host"));
        Assert.Equal(RevenueSamples.SampleDigest, Header(request, "Digest"));

        string header = Header(request, "Signature");
        string signature = header[(header.IndexOf("signature=\"", StringComparison.Ordinal) + 11)..^1];
        Assert.Equal($"keyId=\"{certificate.KeyId}\",algorithm=\"rsa-sha512\",headers=\"(request-target) host date digest\",signature=\"{signature}\"", header);
        using RSA key = certificate.Certificate.GetRSAPublicKey()!;
        Assert.True(key.VerifyData(Encoding.UTF8.GetBytes(signing), Convert.FromBase64String(signature), HashAlgorithmName.SHA512, RSASignaturePadding.Pkcs1));
    }

    [Fact]
    public void AGetHasNoBodySoNoDigest()
    {
        using IeRosCertificate certificate = IeRosTestKit.Certificate();
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://www.ros.ie/paye-employers/v1/rest/handshake?softwareUsed=Argo%20Books&softwareVersion=2.0.28");

        string signing = IeHttpSignature.Sign(request, null, certificate, SampleTime);

        Assert.Equal(
            "(request-target): get /paye-employers/v1/rest/handshake?softwareUsed=Argo%20Books&softwareVersion=2.0.28\n" +
            "host: www.ros.ie\n" +
            "date: Mon, 28 May 2018 16:32:44 GMT",
            signing);
        Assert.False(request.Headers.Contains("Digest"));
        Assert.Contains("headers=\"(request-target) host date\"", Header(request, "Signature"));
    }

    [Fact]
    public void AMethodOverridePostAlsoSignsItsContentTypeAndTheOverrideAsRevenuesSampleDoes()
    {
        using IeRosCertificate certificate = IeRosTestKit.Certificate();
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://softwaretest.ros.ie/paye-employers/v1/rest/rpn/8000075FH/2018?softwareUsed=softwareABC&softwareVersion=1.0.0");
        byte[] body = Encoding.UTF8.GetBytes("employeeIDs=7000043NA-12&employeeIDs=7009397BA-1&employeeIDs=7013003WA-10");
        request.Content = new ByteArrayContent(body);
        request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/x-www-form-urlencoded");
        request.Headers.TryAddWithoutValidation("X-HTTP-Method-Override", "GET");

        string signing = IeHttpSignature.Sign(request, body, certificate, SampleTime);

        Assert.EndsWith("\ncontent-type: application/x-www-form-urlencoded\nx-http-method-override: GET", signing);
        Assert.Contains("headers=\"(request-target) host date digest content-type x-http-method-override\"", Header(request, "Signature"));
    }

    [Fact]
    public void RevenuesSampleKeyIdIsTheWholeCertificateBase64Encoded()
    {
        using X509Certificate2 sample = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(RevenueSamples.SampleKeyId));

        Assert.Equal("CN=TEST, OU=999963213, O=TEST, C=IE", sample.Subject);
        Assert.Equal(RevenueSamples.SampleKeyId, IeHttpSignature.KeyId(sample));
    }

    [Fact]
    public void RevenuesSampleSignatureIsPkcs1WithSha512AsRsaSha512Means()
    {
        using X509Certificate2 sample = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(RevenueSamples.SampleKeyId));
        RSAParameters key = sample.GetRSAPublicKey()!.ExportParameters(false);
        var modulus = new BigInteger(key.Modulus, isUnsigned: true, isBigEndian: true);
        var exponent = new BigInteger(key.Exponent, isUnsigned: true, isBigEndian: true);
        var signature = new BigInteger(Convert.FromBase64String(RevenueSamples.SampleSignature), isUnsigned: true, isBigEndian: true);

        byte[] block = BigInteger.ModPow(signature, exponent, modulus).ToByteArray(isUnsigned: true, isBigEndian: true);

        // The leading zero byte drops off the number: 01, then FF padding, a zero, then SHA-512's DigestInfo and the 64-byte hash.
        Assert.Equal(0x01, block[0]);
        string digestInfo = Convert.ToHexString(block.AsSpan(block.Length - 83, 19));
        Assert.Equal("3051300D060960864801650304020305000440", digestInfo);
    }
}

/// <summary>Text from Revenue's REST_Sample_Http_Messages.zip.</summary>
internal static class RevenueSamples
{
    /// <summary>The body of "Sample HTTP Request with full 'Signature' Header", with its Windows line endings.</summary>
    public static readonly string SampleBody = string.Join("\r\n",
        "{",
        "    \"payslips\": [{",
        "        \"lineItemID\": \"E1-v1\",",
        "        \"employeeID\": {",
        "            \"employeePpsn\": \"00000008P\",",
        "            \"employmentID\": \"1\"",
        "        },",
        "        \"name\": {",
        "            \"firstName\": \"Ann\",",
        "            \"familyName\": \"Doe\"",
        "        },",
        "        \"payFrequency\": \"WEEKLY\",",
        "        \"rpnNumber\": \"5\",",
        "        \"taxCredits\": 63.46,",
        "        \"taxRates\": [{",
        "            \"index\": 1,",
        "            \"rateCutOff\": 650",
        "        }],",
        "        \"calculationBasis\": \"CUMULATIVE\",",
        "        \"payDate\": \"2019-02-01\",",
        "        \"grossPay\": 307.50,",
        "        \"payForIncomeTax\": 307.50,",
        "        \"incomeTaxPaid\": 0,",
        "        \"payForEmployeePRSI\": 307.50,",
        "        \"payForEmployerPRSI\": 307.50,",
        "        \"prsiExempt\": false,",
        "        \"prsiClassDetails\": [{",
        "            \"prsiClass\": \"A0\",",
        "            \"insurableWeeks\": 5",
        "        }],",
        "        \"employeePRSIPaid\": 0,",
        "        \"employerPRSIPaid\": 33.06,",
        "        \"payForUSC\": 307.50,",
        "        \"uscStatus\": \"ORDINARY\",",
        "        \"uscPaid\": 3.07,",
        "        \"lptDeducted\": 3.67",
        "    }]",
        "}");

    public const string SampleDigest = "b1RH7nPCJqiykwDrLSZzG3rKWlwSHhrE4MJdanUYR7IJAG8m4ML5P4TOql6zPObL/+q0rHQVhqLPV67m82pJvQ==";

    /// <summary>The keyId of Revenue's sample messages: a test certificate, Base64 encoded.</summary>
    public const string SampleKeyId =
        "MIIEmTCCA4GgAwIBAgIRAOzckV67HlvuS0APkyVbZWcwDQYJKoZIhvcNAQELBQAwaTELMAkGA1UEBhMCSUUxHjAcBgNVBAoTFVJldmVudWUgQ2" +
        "9tbWlzc2lvbmVyczEgMB4GA1UECxMXUmV2ZW51ZSBPbi1MaW5lIFNlcnZpY2UxGDAWBgNVBAMTD0RFViBST1MgQ0EgMjAyMTAeFw0xODAzMjgx" +
        "MDExNTRaFw0yMjA2MDcxNzMxMTFaMD8xCzAJBgNVBAYTAklFMQ0wCwYDVQQKEwRURVNUMRIwEAYDVQQLEwk5OTk5NjMyMTMxDTALBgNVBAMTBF" +
        "RFU1QwggEiMA0GCSqGSIb3DQEBAQUAA4IBDwAwggEKAoIBAQCOutnwUOV3r74DhDgYLbTqy7cmq+E7QUOI5L7K5G3QhkfKQxwG6yhu02X3rtFx" +
        "YDgFqReGWLHWb5zDQurVfrluN2zR5jXLtQoB2fPAAaW3QKx0i+Vfi03jp7Wy0oix6As3u6wNRPEiLoWpkXDB+7LWMT/O2D19JwKGpTIb2flnKp" +
        "LTZhwBzwxxQHhFhO3titlRocp8ILp9LghJ5kHNn2Xp6+7jJvkmpzEvYd9gHu85hb2WBciS18hpKBFc+im06yWgqBhfWSPEHEyONihhd3uKtqNE" +
        "GYzXvHbrunPNluL6M2xeWaIBj0SlpRIvWl5syjPe7zBzCC4MOpti/siD/iVnAgMBAAGjggFkMIIBYDAfBgNVHSMEGDAWgBShLecYtPbHqwQaTA" +
        "xXr4oPzPT/8DCCAQ8GA1UdIASCAQYwggECMIH/BgsqgnS76CMBAQEBATCB7zAaBggrBgEFBQcCARYOd3d3LnJldmVudWUuaWUwgdAGCCsGAQUF" +
        "BwICMIHDGoHAQ2VydGlmaWNhdGVzIGlzc3VlZCB1bmRlciB0aGlzIENQIGFyZSBxdWFsaWZpZWQgY2VydGlmaWNhdGVzIHVuZGVyIHRoZSBFbG" +
        "VjdHJvbmljIENvbW1lcmNlIEFjdCAyMDAwIGZvciB1c2UgYnkgQXBwcm92ZWQgb3IgQXV0aG9yaXNlZCBwZXJzb25zIG9ubHkgdG8gY29tbXVu" +
        "aWNhdGUgd2l0aCB0aGUgUmV2ZW51ZSBDb21taXNzaW9uZXJzMAsGA1UdDwQEAwIGwDAdBgNVHQ4EFgQUgaZmjJnbBP/Vx+p2z+i0p5IK1ZMwDQ" +
        "YJKoZIhvcNAQELBQADggEBAEYF/KwCHtSVkmCSq4YEPDMbey5RQieQQSTF2gsJdTwZo+TAlCBAaNJ1mKqxi97BeOEfWiv2DxNoKTnE1ab+g/Cj" +
        "MHN1EnYUOEjacEXLPb685yRsjG+A8GJSKra6ceDkoHE2OI1cLX7Nq2XtlSCNs4JVcGoro9leL3ZG8cNBvrOeRT+3/48wLh/na1V+fKASw+zlzy" +
        "2GomYVf1Lbl48g73NEV4M9KEeNxBkfg01MTBlYnkDnykNSLcYlmx1+SWm6WzO8FqDs08HT0MNtcTSwjXc1s9YyIU1aFRtGL4PKH/2PpWI7Z6xq" +
        "AuV9CO8tW389mDeZf+Tnno7tZDVL0t0OlVk=";

    /// <summary>The signature of Revenue's sample payroll submission request.</summary>
    public const string SampleSignature =
        "AFwoHowD6AEcPfVVS6KK2r94+JLeknQzc77kerqiGMB0xGDlGUZ0w+YnxA98MPHMhO4cW4QQRjR7/BOnI/PrhwyKkTTEEHMNyP9RcLLXqJRWUr" +
        "zMcg24eH4YwO21hjeGjHIZ6sDckhTdye2jACrytUM/ebRb1EcrmrZMICMLF8W+bxVJQXkQPDeZPmVDgvcj7lDnEc9Td8mx/1bqChS3LXXUtBOq" +
        "N0DaiiieMgO44QQtvALBX3lwxj0BzU/9oIz69FRV2UH6qRPdBNMv1Kxv+Ht3OFxLMmaDWvTJB7H/ubUpr7iLF/crOaNV6oduPH2tVmc+VudEpi" +
        "eZdO345IajTA==";
}
