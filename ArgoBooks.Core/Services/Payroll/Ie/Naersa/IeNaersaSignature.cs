using System.Globalization;
using System.Text;
using ArgoBooks.Core.Services.Payroll.Ie.Ros;

namespace ArgoBooks.Core.Services.Payroll.Ie.Naersa;

/// <summary>Signs a NAERSA call as its Payroll API Specification Guide 1.6.4.3 sets out: R7's rsa-sha512 HTTP Signature over NAERSA's own header order and date form.</summary>
public static class IeNaersaSignature
{
    /// <summary>The Date header in UTC with milliseconds, such as "2018-01-01T12:00:00.000Z", as every NAERSA sample has it.</summary>
    public static string Date(DateTimeOffset now) => now.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    /// <summary>Adds Host, Date, a Digest for a body, and the Signature over "(request-target) date host", then "digest" on a POST.</summary>
    /// <param name="body">The bytes the request sends, or null for a GET, which NAERSA refuses a Digest on (MFFINTERR0061).</param>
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
            new(IeHttpSignature.RequestTargetName, IeHttpSignature.RequestTarget(request.Method, uri)),
            new("date", date),
            new("host", host),
        };

        request.Headers.Remove("Digest");
        if (body != null)
        {
            string digest = IeHttpSignature.Digest(body);
            request.Headers.TryAddWithoutValidation("Digest", digest);
            signed.Add(new("digest", digest));
        }

        string signing = IeHttpSignature.SigningString(signed);
        string signature = Convert.ToBase64String(certificate.Sign(Encoding.UTF8.GetBytes(signing)));
        request.Headers.Remove("Signature");
        request.Headers.TryAddWithoutValidation("Signature", IeHttpSignature.Header(certificate.KeyId, signed.Select(h => h.Key), signature));
        return signing;
    }
}
