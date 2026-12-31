using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using ArgoBooks.Core.Services.Payroll.Ie.Naersa;
using ArgoBooks.Core.Services.Payroll.Ie.Ros;
using ArgoBooks.Tests.Services.Payroll.Ie.Ros;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie.Naersa;

/// <summary>NAERSA clients over R7's stub handler and test certificate, set up either as NAERSA's spec samples are or as Argo Books runs.</summary>
internal static class IeNaersaTestKit
{
    /// <summary>The X-trace-id in every sample of NAERSA's spec.</summary>
    public static readonly Guid TraceId = Guid.Parse("550e8400-e29b-41d4-a716-446655440000");

    /// <summary>The Date every sample of NAERSA's spec signs.</summary>
    public static readonly DateTimeOffset SampleNow = new(2018, 1, 1, 12, 0, 0, TimeSpan.Zero);

    public const string SampleHost = "b2b.myfuturefund-nonprod.ie";

    /// <summary>Named as NAERSA's samples are: Payroll_Software 1.2.2 calling as agent 99999A, at the samples' moment.</summary>
    public static IeRosClientOptions SampleOptions(List<TimeSpan>? waits = null) => IeRosTestKit.Options(waits) with
    {
        SoftwareUsed = "Payroll_Software",
        SoftwareVersion = "1.2.2",
        AgentTain = "99999A",
        Clock = new FixedClock(SampleNow),
    };

    /// <summary>A client as the spec's samples call NAERSA: the EXT address, which only the stub ever answers.</summary>
    public static IeNaersaClient SampleClient(IeRosStub stub, List<TimeSpan>? waits = null) =>
        new(stub, IeRosTestKit.Certificate(), SampleOptions(waits), IeNaersaClient.TestBaseUrl, () => TraceId);

    /// <summary>A client as Argo Books makes one: the live address, Argo Books' name and version, the employer's own certificate.</summary>
    public static IeNaersaClient Client(IeRosStub stub, IeRosClientOptions? options = null) =>
        new(stub, IeRosTestKit.Certificate(), options ?? IeRosTestKit.Options(), IeNaersaClient.LiveBaseUrl, () => TraceId);

    /// <summary>A NAERSA answer with the trace id echoed back, as every sample's response headers show.</summary>
    public static IeRosStub Naersa(this IeRosStub stub, string json, HttpStatusCode status = HttpStatusCode.OK) =>
        stub.Answer(request =>
        {
            var response = new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            if (request.Headers.TryGetValues("X-trace-id", out IEnumerable<string>? trace))
                response.Headers.TryAddWithoutValidation("X-trace-id", trace);
            response.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
            return response;
        });

    public static string Fixture(string name) => IeFileFixtures.Text("naersa", "api", name);

    /// <summary>The string a request signed, rebuilt from what went on the wire in the order its Signature's headers parameter names.</summary>
    public static string SigningString(IeRosSeen seen)
    {
        var lines = new List<string>();
        foreach (string name in seen.SignatureParts()["headers"].Split(' '))
        {
            string value = name == "(request-target)"
                ? seen.Method.Method.ToLowerInvariant() + " " + seen.Uri.PathAndQuery
                : seen.Header(name);
            lines.Add(name + ": " + value);
        }
        return string.Join("\n", lines);
    }

    /// <summary>Checks the signature verifies against the certificate's public key over the string rebuilt from the wire.</summary>
    public static void AssertSigned(IeRosSeen seen)
    {
        using IeRosCertificate certificate = IeRosTestKit.Certificate();
        IReadOnlyDictionary<string, string> parts = seen.SignatureParts();
        Assert.Equal(certificate.KeyId, parts["keyId"]);
        Assert.Equal("rsa-sha512", parts["algorithm"]);
        using RSA key = certificate.Certificate.GetRSAPublicKey()!;
        Assert.True(key.VerifyData(Encoding.UTF8.GetBytes(SigningString(seen)), Convert.FromBase64String(parts["signature"]), HashAlgorithmName.SHA512, RSASignaturePadding.Pkcs1));
    }
}
