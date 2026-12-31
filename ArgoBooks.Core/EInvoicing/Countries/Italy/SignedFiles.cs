using System.Text;
using Org.BouncyCastle.Cms;

namespace ArgoBooks.Core.EInvoicing.Italian;

/// <summary>Takes the XML out of a CAdES-signed .p7m file, in its binary or base64 form; plain XML comes back as it is.</summary>
public static class SignedFiles
{
    public static byte[] Unwrap(byte[] content)
    {
        if (LooksLikeXml(content))
            return content;

        if (TryCms(content) is { } inner)
            return inner;

        if (TryBase64(content) is { } decoded && TryCms(decoded) is { } fromBase64)
            return fromBase64;

        return content;
    }

    public static bool IsSigned(string? fileName) => fileName?.EndsWith(".p7m", StringComparison.OrdinalIgnoreCase) == true;

    private static byte[]? TryCms(byte[] content)
    {
        try
        {
            var signed = new CmsSignedData(content);
            if (signed.SignedContent == null)
                return null;
            using var stream = new MemoryStream();
            signed.SignedContent.Write(stream);
            var inner = stream.ToArray();
            return LooksLikeXml(inner) ? inner : Unwrap(inner);
        }
        catch (Exception e) when (e is CmsException or IOException or ArgumentException or InvalidCastException or Org.BouncyCastle.Asn1.Asn1Exception)
        {
            return null;
        }
    }

    private static byte[]? TryBase64(byte[] content)
    {
        try
        {
            var text = Encoding.ASCII.GetString(content).Trim();
            return text.Length == 0 ? null : Convert.FromBase64String(text);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static bool LooksLikeXml(byte[] content)
    {
        var start = content.Length >= 3 && content[0] == 0xEF && content[1] == 0xBB && content[2] == 0xBF ? 3 : 0;
        while (start < content.Length && content[start] is (byte)' ' or (byte)'\r' or (byte)'\n' or (byte)'\t')
            start++;
        return start < content.Length && content[start] == (byte)'<';
    }
}
