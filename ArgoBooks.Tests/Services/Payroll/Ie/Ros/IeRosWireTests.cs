using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Ros;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie.Ros;

/// <summary>The signature checked the way Revenue checks it, against the raw request that reaches a listener on this computer through .NET's real HTTP handler.</summary>
public class IeRosWireTests
{
    [Fact]
    public async Task AGetArrivesWithTheHeadersItWasSignedOver()
    {
        using var listener = new LoopbackListener();
        using IeRosClient client = listener.Client();

        await client.HandshakeAsync("1234567FA");

        RawRequest seen = listener.Seen.Single();
        Assert.Equal("GET", seen.Method);
        Assert.Equal("/paye-employers/v1/rest/handshake?employerRegistrationNumber=1234567FA&softwareUsed=Argo%20Books&softwareVersion=2.0.28", seen.Target);
        AssertVerifies(seen);
    }

    [Fact]
    public async Task APostArrivesWithTheDigestOfTheBytesSent()
    {
        using var listener = new LoopbackListener();
        using IeRosClient client = listener.Client();

        await client.NewRpnAsync(IeRpnFiles.For(IeFileStaff.Company(), 2027, IeFileStaff.Morning, IeFileStaff.Version), 1);

        RawRequest seen = listener.Seen.Single();
        Assert.Equal("POST", seen.Method);
        Assert.Equal(Convert.ToBase64String(SHA512.HashData(seen.Body)), seen.Headers["digest"]);
        AssertVerifies(seen);
    }

    [Fact]
    public async Task AMethodOverrideArrivesWithTheContentTypeItWasSignedOver()
    {
        using var listener = new LoopbackListener();
        using IeRosClient client = listener.Client();

        await client.LookUpRpnsAsync("1234567FA", 2027, [.. Enumerable.Range(1, 100).Select(n => $"{n:0000000}A-{n}")]);

        RawRequest seen = listener.Seen.Single();
        Assert.Equal("GET", seen.Headers["x-http-method-override"]);
        AssertVerifies(seen);
    }

    private static void AssertVerifies(RawRequest seen)
    {
        Dictionary<string, string> parts = seen.Headers["signature"].Split("\",")
            .Select(p => p.Split('=', 2))
            .ToDictionary(p => p[0], p => p[1].Trim('"'));
        string signing = string.Join("\n", parts["headers"].Split(' ').Select(name =>
            name + ": " + (name == "(request-target)" ? seen.Method.ToLowerInvariant() + " " + seen.Target : seen.Headers[name])));

        using X509Certificate2 certificate = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(parts["keyId"]));
        using RSA key = certificate.GetRSAPublicKey()!;
        Assert.Equal("rsa-sha512", parts["algorithm"]);
        Assert.True(key.VerifyData(Encoding.UTF8.GetBytes(signing), Convert.FromBase64String(parts["signature"]), HashAlgorithmName.SHA512, RSASignaturePadding.Pkcs1),
            "The signature doesn't verify over:\n" + signing);
    }

    private sealed record RawRequest(string Method, string Target, Dictionary<string, string> Headers, byte[] Body);

    /// <summary>Accepts connections on 127.0.0.1, keeps each request's bytes as they arrived, and answers every one with an empty JSON object.</summary>
    private sealed class LoopbackListener : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();

        public LoopbackListener()
        {
            _listener.Start();
            _ = Task.Run(Serve);
        }

        public List<RawRequest> Seen { get; } = [];

        public IeRosClient Client()
        {
            int port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            return new IeRosClient(new HttpClientHandler { UseProxy = false }, IeRosTestKit.Certificate(), IeRosTestKit.Options(), $"http://127.0.0.1:{port}/paye-employers/v1/rest");
        }

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Stop();
        }

        private async Task Serve()
        {
            while (!_stop.IsCancellationRequested)
            {
                using TcpClient connection = await _listener.AcceptTcpClientAsync(_stop.Token);
                NetworkStream stream = connection.GetStream();
                RawRequest request = await Read(stream);
                lock (Seen)
                    Seen.Add(request);
                byte[] answer = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{}");
                await stream.WriteAsync(answer, _stop.Token);
            }
        }

        private async Task<RawRequest> Read(NetworkStream stream)
        {
            var received = new List<byte>();
            var buffer = new byte[8192];
            int headerEnd;
            while ((headerEnd = IndexOf(received, "\r\n\r\n"u8.ToArray())) < 0)
                received.AddRange(buffer.AsSpan(0, await stream.ReadAsync(buffer, _stop.Token)).ToArray());

            string[] lines = Encoding.ASCII.GetString(received.GetRange(0, headerEnd).ToArray()).Split("\r\n");
            string[] requestLine = lines[0].Split(' ');
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in lines.Skip(1))
            {
                int colon = line.IndexOf(':');
                headers[line[..colon].Trim().ToLowerInvariant()] = line[(colon + 1)..].Trim();
            }

            int length = headers.TryGetValue("content-length", out string? value) ? int.Parse(value) : 0;
            while (received.Count < headerEnd + 4 + length)
                received.AddRange(buffer.AsSpan(0, await stream.ReadAsync(buffer, _stop.Token)).ToArray());
            return new RawRequest(requestLine[0], requestLine[1], headers, received.GetRange(headerEnd + 4, length).ToArray());
        }

        private static int IndexOf(List<byte> bytes, byte[] pattern)
        {
            for (int i = 0; i + pattern.Length <= bytes.Count; i++)
            {
                if (pattern.Select((b, j) => bytes[i + j] == b).All(x => x))
                    return i;
            }
            return -1;
        }
    }
}
