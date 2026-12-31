using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace ArgoBooks.Core.Services.Payroll.Ie.Ros;

/// <summary>Signs a request with HTTP Signatures (draft-cavage-08) as Revenue's REST Web Service Integration Guide 4.1 sets out; NAERSA takes the same signature.</summary>
public static class IeHttpSignature
{
    public const string Algorithm = "rsa-sha512";

    public const string RequestTargetName = "(request-target)";

    public const string OverrideHeader = "X-HTTP-Method-Override";

    /// <summary>Base64 of the SHA-512 of the body exactly as sent, with no algorithm prefix, as Revenue's sample Digest header has it.</summary>
    public static string Digest(ReadOnlySpan<byte> body) => Convert.ToBase64String(SHA512.HashData(body));

    /// <summary>The Date header in GMT, such as "Mon, 28 May 2018 16:32:44 GMT".</summary>
    public static string Date(DateTimeOffset now) => now.UtcDateTime.ToString("r", CultureInfo.InvariantCulture);

    /// <summary>The lower-case method, a space, then the path and query as they go on the wire.</summary>
    public static string RequestTarget(HttpMethod method, Uri uri) => method.Method.ToLowerInvariant() + " " + uri.PathAndQuery;

    /// <summary>The certificate Base64 encoded, as the keyId carries it.</summary>
    public static string KeyId(X509Certificate2 certificate) => Convert.ToBase64String(certificate.RawData);

    /// <summary>Each header as its lower-case name, a colon, a space and the trimmed value, one to a line in the order the headers parameter lists them.</summary>
    public static string SigningString(IEnumerable<KeyValuePair<string, string>> headers) =>
        string.Join('\n', headers.Select(h => h.Key.ToLowerInvariant() + ": " + h.Value.Trim()));

    /// <summary>The Signature header's value, laid out as in Revenue's sample messages.</summary>
    public static string Header(string keyId, IEnumerable<string> names, string signature) =>
        $"keyId=\"{keyId}\",algorithm=\"{Algorithm}\",headers=\"{string.Join(' ', names)}\",signature=\"{signature}\"";

    /// <summary>Adds Host, Date, Digest for a body, and Signature over them; a method override POST also signs its content type and the override, as Revenue's sample does.</summary>
    /// <param name="body">The bytes the request sends, or null for a GET.</param>
    /// <returns>The string that was signed.</returns>
    public static string Sign(HttpRequestMessage request, byte[]? body, IeRosCertificate certificate, DateTimeOffset now)
    {
        Uri uri = request.RequestUri ?? throw new ArgumentException("The request has no address.", nameof(request));
        string host = uri.Authority;
        string date = Date(now);
        request.Headers.Host = host;
        request.Headers.Remove("Date");
        request.Headers.TryAddWithoutValidation("Date", date);

        var signed = new List<KeyValuePair<string, string>>
        {
            new(RequestTargetName, RequestTarget(request.Method, uri)),
            new("host", host),
            new("date", date),
        };

        if (body != null)
        {
            string digest = Digest(body);
            request.Headers.Remove("Digest");
            request.Headers.TryAddWithoutValidation("Digest", digest);
            signed.Add(new("digest", digest));
        }

        if (request.Headers.TryGetValues(OverrideHeader, out IEnumerable<string>? overrides))
        {
            signed.Add(new("content-type", request.Content?.Headers.ContentType?.ToString() ?? string.Empty));
            signed.Add(new("x-http-method-override", string.Join(", ", overrides)));
        }

        string signing = SigningString(signed);
        string signature = Convert.ToBase64String(certificate.Sign(Encoding.UTF8.GetBytes(signing)));
        request.Headers.Remove("Signature");
        request.Headers.TryAddWithoutValidation("Signature", Header(certificate.KeyId, signed.Select(h => h.Key), signature));
        return signing;
    }
}
