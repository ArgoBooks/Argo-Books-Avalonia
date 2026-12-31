using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using ArgoBooks.Core.Services.Payroll.Ie.Naersa;
using ArgoBooks.Core.Services.Payroll.Ie.Ros;
using ArgoBooks.Tests.Services.Payroll.Ie.Ros;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie.Naersa;

/// <summary>Each JSON sample's "headers &amp; Signing string" in NAERSA's Payroll API Specification Guide 1.6.4.3 and its connectivity guide, rebuilt byte for byte from what the client sends.</summary>
public class IeNaersaSignatureTests
{
    private static async Task<IeRosSeen> Sent(Func<IeNaersaClient, Task> call, string answer)
    {
        var stub = new IeRosStub().Naersa(answer);
        using IeNaersaClient client = IeNaersaTestKit.SampleClient(stub);
        await call(client);
        return stub.Last;
    }

    private static void AssertSample(IeRosSeen seen, string expected)
    {
        Assert.Equal(expected, IeNaersaTestKit.SigningString(seen));
        IeNaersaTestKit.AssertSigned(seen);
    }

    [Fact]
    public async Task AepnDownload_SignsSection3_1_3_2sString()
    {
        IeRosSeen seen = await Sent(c => c.DownloadAepnBatchAsync("1234567T", 3), IeNaersaTestKit.Fixture("downloadpayrollaepn-response.json"));

        Assert.Equal("(request-target) date host", seen.SignatureParts()["headers"]);
        AssertSample(seen, """
            (request-target): get /payrollapi/v1/aepn/downloadpayrollaepn/1234567T?softwareUsed=Payroll_Software&softwareVersion=1.2.2&agentTAIN=99999A&batchNumber=3
            date: 2018-01-01T12:00:00.000Z
            host: b2b.myfuturefund-nonprod.ie
            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task CheckStatus_SignsSection3_3_3sString()
    {
        IeRosSeen seen = await Sent(c => c.CheckStatusAsync(2025, "1234567T", "Week_01", "Week_01_02"), IeNaersaTestKit.Fixture("checkstatus-response.json"));

        AssertSample(seen, """
            (request-target): get /payrollapi/v1/contributions/checkstatus/2025/1234567T/Week_01/Week_01_02?softwareUsed=Payroll_Software&softwareVersion=1.2.2&agentTAIN=99999A
            date: 2018-01-01T12:00:00.000Z
            host: b2b.myfuturefund-nonprod.ie
            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task ErrorDetails_SignsSection3_4_3_2sString()
    {
        IeRosSeen seen = await Sent(c => c.ErrorDetailsAsync(2025, "1234567T", "Week_01", "Week_01_02"), IeNaersaTestKit.Fixture("errordetails-response.json"));

        AssertSample(seen, """
            (request-target): get /payrollapi/v1/contributions/errordetails/2025/1234567T/Week_01/Week_01_02?softwareUsed=Payroll_Software&softwareVersion=1.2.2&agentTAIN=99999A
            date: 2018-01-01T12:00:00.000Z
            host: b2b.myfuturefund-nonprod.ie
            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task ReconSummary_SignsSection3_5_3_2sString()
    {
        IeRosSeen seen = await Sent(c => c.ReconSummaryAsync("1234567T", new DateTime(2025, 10, 12), new DateTime(2025, 12, 12)), IeNaersaTestKit.Fixture("reconsummary-response.json"));

        AssertSample(seen, """
            (request-target): get /payrollapi/v1/contributions/reconsummary/1234567T/2025-10-12/2025-12-12?softwareUsed=Payroll_Software&softwareVersion=1.2.2&agentTAIN=99999A
            date: 2018-01-01T12:00:00.000Z
            host: b2b.myfuturefund-nonprod.ie
            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task ReconDetails_SignsSection3_6_3_2sString()
    {
        IeRosSeen seen = await Sent(c => c.ReconDetailsBatchAsync(2025, "1234567T", "Week_01", 3), IeNaersaTestKit.Fixture("recondetails-response.json"));

        AssertSample(seen, """
            (request-target): get /payrollapi/v1/contributions/recondetails/2025/1234567T/Week_01?softwareUsed=Payroll_Software&softwareVersion=1.2.2&agentTAIN=99999A&batchNumber=3
            date: 2018-01-01T12:00:00.000Z
            host: b2b.myfuturefund-nonprod.ie
            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task Handshake_SignsTheConnectivityGuides3_1_5String()
    {
        var stub = new IeRosStub().Answer(_ => new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("{\n\"Handshake successful.\"\n}") });
        using IeNaersaClient client = IeNaersaTestKit.SampleClient(stub);

        await client.HandshakeAsync("1234567T");

        AssertSample(stub.Last, """
            (request-target): get /payrollapi/v1/handshake?softwareUsed=Payroll_Software&softwareVersion=1.2.2&agentTAIN=99999A
            date: 2018-01-01T12:00:00.000Z
            host: b2b.myfuturefund-nonprod.ie
            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void ContributionUpload_SignsSection3_2_3_2sString_WithTheDigestOfTheBodyAsSent()
    {
        byte[] body = Encoding.UTF8.GetBytes("""{"data":{"requestType":"submission"}}""");
        using var request = new HttpRequestMessage(HttpMethod.Post,
            "https://b2b.myfuturefund-nonprod.ie/payrollapi/v1/contributions/updatecontributions/2025/1234567T/Week_01/Week_01_02?softwareUsed=Payroll_Software&softwareVersion=1.2.2&agentTAIN=99999A&fileDate=2025-10-12");
        using IeRosCertificate certificate = IeRosTestKit.Certificate();

        string signed = IeNaersaSignature.Sign(request, body, certificate, IeNaersaTestKit.SampleNow);

        string digest = Convert.ToBase64String(SHA512.HashData(body));
        Assert.Equal($"""
            (request-target): post /payrollapi/v1/contributions/updatecontributions/2025/1234567T/Week_01/Week_01_02?softwareUsed=Payroll_Software&softwareVersion=1.2.2&agentTAIN=99999A&fileDate=2025-10-12
            date: 2018-01-01T12:00:00.000Z
            host: b2b.myfuturefund-nonprod.ie
            digest: {digest}
            """.ReplaceLineEndings("\n"), signed);
        Assert.Equal(digest, request.Headers.GetValues("Digest").Single());
        Assert.Equal("2018-01-01T12:00:00.000Z", request.Headers.NonValidated["Date"].ToString());
        Assert.Equal("b2b.myfuturefund-nonprod.ie", request.Headers.Host);

        string header = request.Headers.NonValidated["Signature"].ToString();
        Assert.StartsWith($"keyId=\"{certificate.KeyId}\",algorithm=\"rsa-sha512\",headers=\"(request-target) date host digest\",signature=\"", header);
        string signature = header[(header.IndexOf("signature=\"", StringComparison.Ordinal) + 11)..^1];
        using RSA key = certificate.Certificate.GetRSAPublicKey()!;
        Assert.True(key.VerifyData(Encoding.UTF8.GetBytes(signed), Convert.FromBase64String(signature), HashAlgorithmName.SHA512, RSASignaturePadding.Pkcs1));
    }

    [Fact]
    public void TheDateIsNaersasIsoForm_InUtcWithMilliseconds()
    {
        Assert.Equal("2018-01-01T12:00:00.000Z", IeNaersaSignature.Date(IeNaersaTestKit.SampleNow));
        Assert.Equal("2027-01-29T09:30:15.250Z", IeNaersaSignature.Date(new DateTimeOffset(2027, 1, 29, 10, 30, 15, 250, TimeSpan.FromHours(1))));
    }

    [Fact]
    public void AGet_HasNoDigest_WhichNaersaRefusesOnAGet()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://b2b.myfuturefund.ie/payrollapi/v1/handshake?softwareUsed=Argo%20Books&softwareVersion=2.0.28&employerReg=1234567FA");
        using IeRosCertificate certificate = IeRosTestKit.Certificate();

        string signed = IeNaersaSignature.Sign(request, null, certificate, IeRosTestKit.Now);

        Assert.False(request.Headers.Contains("Digest"));
        Assert.Equal("""
            (request-target): get /payrollapi/v1/handshake?softwareUsed=Argo%20Books&softwareVersion=2.0.28&employerReg=1234567FA
            date: 2027-01-29T09:30:15.000Z
            host: b2b.myfuturefund.ie
            """.ReplaceLineEndings("\n"), signed);
    }
}
