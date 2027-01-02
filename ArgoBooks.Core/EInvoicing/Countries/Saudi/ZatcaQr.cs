using System.Globalization;
using System.Text;

namespace ArgoBooks.Core.EInvoicing.Saudi;

/// <summary>The QR code ZATCA asks every Saudi invoice to print: tag, length and value fields, base64 encoded.</summary>
public static class ZatcaQr
{
    /// <summary>The longest QR payload ZATCA accepts, in base64 characters.</summary>
    public const int MaxLength = 700;

    /// <param name="issuedAt">The time of issue, written in UTC as ZATCA reads it.</param>
    /// <param name="hash">The document's base64 hash (tag 6).</param>
    /// <param name="signature">The stamp's signature value (tag 7).</param>
    /// <param name="publicKey">The unit's public key (tag 8).</param>
    /// <param name="certificateSignature">ZATCA's signature on the unit's certificate (tag 9), which only a simplified invoice carries.</param>
    public static string Payload(string sellerName, string vatNumber, DateTime issuedAt, decimal total, decimal vat,
        string hash, byte[] signature, byte[] publicKey, byte[]? certificateSignature)
    {
        using var stream = new MemoryStream();
        Text(stream, 1, sellerName);
        Text(stream, 2, vatNumber);
        Text(stream, 3, issuedAt.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
        Text(stream, 4, total.ToString("0.00", CultureInfo.InvariantCulture));
        Text(stream, 5, vat.ToString("0.00", CultureInfo.InvariantCulture));
        Text(stream, 6, hash);
        Field(stream, 7, signature);
        Field(stream, 8, publicKey);
        if (certificateSignature != null)
            Field(stream, 9, certificateSignature);
        return Convert.ToBase64String(stream.ToArray());
    }

    /// <summary>Reads the first five fields back, as a buyer's phone app would show them.</summary>
    public static IReadOnlyDictionary<int, string> Read(string payload)
    {
        var bytes = Convert.FromBase64String(payload);
        var fields = new Dictionary<int, string>();
        for (var i = 0; i + 1 < bytes.Length;)
        {
            int tag = bytes[i], length = bytes[i + 1];
            if (tag <= 6 && i + 2 + length <= bytes.Length)
                fields[tag] = Encoding.UTF8.GetString(bytes, i + 2, length);
            i += 2 + length;
        }
        return fields;
    }

    private static void Text(Stream stream, byte tag, string value) => Field(stream, tag, Encoding.UTF8.GetBytes(value));

    private static void Field(Stream stream, byte tag, byte[] value)
    {
        if (value.Length > 255)
            throw new ArgumentException($"QR field {tag} is longer than 255 bytes.");
        stream.WriteByte(tag);
        stream.WriteByte((byte)value.Length);
        stream.Write(value);
    }
}
