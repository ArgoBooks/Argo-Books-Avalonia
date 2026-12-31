using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using ArgoBooks.Core.Services.Payroll.Ie.Ros;

namespace ArgoBooks.Tests.Services.Payroll.Ie.Ros;

/// <summary>A ROS certificate made in the test, a fixed clock, and a client whose handler answers from a queue instead of the network.</summary>
internal static class IeRosTestKit
{
    /// <summary>The password Revenue's integration guide works through in its Appendix A.</summary>
    public const string Password = "Password123";

    public const string AppVersion = "2.0.28";

    public static readonly DateTimeOffset Now = new(2027, 1, 29, 9, 30, 15, TimeSpan.Zero);

    /// <summary>Noon UTC, so the local day is 30 June 2028 wherever the tests run.</summary>
    public static readonly DateTimeOffset NotAfter = new(2028, 6, 30, 12, 0, 0, TimeSpan.Zero);

    private static readonly Lazy<(byte[] Pkcs12, byte[] PlainPassword, byte[] CertificateOnly)> Files = new(Make);

    /// <summary>A PKCS#12 file locked the way ROS locks one: with Base64(MD5(the password)).</summary>
    public static byte[] RosFile => Files.Value.Pkcs12;

    /// <summary>The same key and certificate locked with the typed password itself.</summary>
    public static byte[] PlainPasswordFile => Files.Value.PlainPassword;

    /// <summary>The certificate without its private key, locked as ROS locks one.</summary>
    public static byte[] CertificateOnlyFile => Files.Value.CertificateOnly;

    public static IeRosCertificate Certificate() => IeRosCertificate.Open(RosFile, Password);

    public static IeRosClientOptions Options(List<TimeSpan>? waits = null) => new(AppVersion)
    {
        Clock = new FixedClock(Now),
        Delay = (wait, _) =>
        {
            waits?.Add(wait);
            return Task.CompletedTask;
        },
    };

    public static IeRosClient Client(IeRosStub stub, IeRosClientOptions? options = null) =>
        new(stub, Certificate(), options ?? Options());

    private static (byte[], byte[], byte[]) Make()
    {
        using RSA key = RSA.Create(2048);
        var request = new CertificateRequest("CN=Argo Books test, OU=999900001, O=TEST, C=IE", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using X509Certificate2 certificate = request.CreateSelfSigned(NotAfter.AddYears(-2), NotAfter);
        using X509Certificate2 publicOnly = X509CertificateLoader.LoadCertificate(certificate.RawData);
        string hashed = IeRosCertificate.PasswordFor(Password);
        return (
            certificate.Export(X509ContentType.Pkcs12, hashed),
            certificate.Export(X509ContentType.Pkcs12, Password),
            new X509Certificate2Collection(publicOnly).Export(X509ContentType.Pkcs12, hashed)!);
    }
}

/// <summary>A clock stopped at one moment, so the Date header and the signature are the same every run.</summary>
internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

/// <summary>One request as the stub saw it, with every header as it would go on the wire.</summary>
internal sealed record IeRosSeen(HttpMethod Method, Uri Uri, IReadOnlyDictionary<string, string> Headers, byte[]? Body)
{
    public string Text => Body == null ? string.Empty : Encoding.UTF8.GetString(Body);

    public string Header(string name) => Headers.TryGetValue(name, out string? value) ? value : string.Empty;

    /// <summary>The Signature header's parts by name: keyId, algorithm, headers and signature.</summary>
    public IReadOnlyDictionary<string, string> SignatureParts()
    {
        var parts = new Dictionary<string, string>();
        foreach (string part in Header("Signature").Split("\","))
        {
            int equals = part.IndexOf('=');
            parts[part[..equals]] = part[(equals + 1)..].Trim('"');
        }
        return parts;
    }
}

/// <summary>Answers each request with the next queued response and keeps what was sent; with nothing queued it fails rather than reach Revenue.</summary>
internal sealed class IeRosStub : HttpMessageHandler
{
    private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> _answers = new();

    public List<IeRosSeen> Seen { get; } = [];

    public IeRosSeen Last => Seen[^1];

    public IeRosStub Answer(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        Answer(_ => new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") });

    public IeRosStub Answer(Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        _answers.Enqueue(answer);
        return this;
    }

    public IeRosStub Fail(Exception exception) => Answer(_ => throw exception);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        byte[]? body = request.Content == null ? null : await request.Content.ReadAsByteArrayAsync(cancellationToken);
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, HeaderStringValues> header in request.Headers.NonValidated)
            headers[header.Key] = string.Join(", ", header.Value);
        if (request.Content != null)
        {
            foreach (KeyValuePair<string, HeaderStringValues> header in request.Content.Headers.NonValidated)
                headers[header.Key] = string.Join(", ", header.Value);
        }

        Seen.Add(new IeRosSeen(request.Method, request.RequestUri!, headers, body));
        if (_answers.Count == 0)
            throw new InvalidOperationException("No answer is queued for " + request.RequestUri);
        return _answers.Dequeue()(request);
    }
}
